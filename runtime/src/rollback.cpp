#include "ps2/rollback.hpp"

#include "rollback_net.hpp"

#define GEKKONET_STATIC
#define GEKKONET_NO_ASIO
#include "gekkonet.h"

#include "ps2/memory.hpp"
#include "ps2/state.hpp"
#include "ps2/system.hpp"

#include <algorithm>
#include <array>
#include <atomic>
#include <condition_variable>
#include <deque>
#include <mutex>
#include <thread>
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <fstream>
#include <functional>
#include <iterator>
#include <memory>
#include <string>
#include <vector>

namespace ps2 {
// system.cpp: the machine without the picture memory (drawn again anyway). mark(name) is called before each part.
void rollback_state(state::Stream &s, const std::function<void(const char *)> &mark);
void rollback_loaded();
void rollback_pad(int pad, const rollback::Input &in);
void rollback_plug_in();
void rollback_sync(); // until the VU thread has done everything given to it
}

namespace ps2::rollback {
namespace {

using Clock = std::chrono::steady_clock;
double since(Clock::time_point t) { return std::chrono::duration<double, std::milli>(Clock::now() - t).count(); }

constexpr int kSlots = 16;
constexpr std::size_t kInputs = 1024;

struct Section { const char *name; std::size_t at; };
struct Snapshot {
    std::uint64_t frame = ~0ull;
    std::unique_ptr<std::uint8_t[]> data;
    std::size_t size = 0;
    std::vector<Section> sections;
};

constexpr std::size_t kCapacity = 48u << 20;

// The 32 MB of main memory are most of a state: four threads copy them in about a third of the time.
class Copier {
public:
    Copier() { for (int i = 0; i < kHelpers; ++i) std::thread([this, i] { work(i + 1); }).detach(); }
    void copy(void *to, const void *from, std::size_t size) {
        if (size < (1u << 20)) { std::memcpy(to, from, size); return; }
        {
            std::lock_guard lock(mutex_);
            to_ = static_cast<std::uint8_t *>(to);
            from_ = static_cast<const std::uint8_t *>(from);
            size_ = size;
            left_.store(kHelpers, std::memory_order_relaxed);
            ++job_;
        }
        go_.notify_all();
        part(0);
        while (left_.load(std::memory_order_acquire)) std::this_thread::yield();
    }
private:
    static constexpr int kHelpers = 3;
    void part(int i) {
        const std::size_t each = (size_ / (kHelpers + 1)) & ~std::size_t{4095}, at = each * static_cast<std::size_t>(i);
        std::memcpy(to_ + at, from_ + at, i == kHelpers ? size_ - at : each);
    }
    void work(int i) {
        std::uint64_t seen = 0;
        for (;;) {
            {
                std::unique_lock lock(mutex_);
                go_.wait(lock, [&] { return job_ != seen; });
                seen = job_;
            }
            part(i);
            left_.fetch_sub(1, std::memory_order_release);
        }
    }
    std::mutex mutex_;
    std::condition_variable go_;
    std::uint64_t job_ = 0;
    std::atomic<int> left_{0};
    std::uint8_t *to_ = nullptr;
    const std::uint8_t *from_ = nullptr;
    std::size_t size_ = 0;
};
Copier &copier() { static Copier *c = new Copier; return *c; }

class Loader : public state::Stream {
public:
    Loader(const std::uint8_t *data, std::size_t size) : Stream(false), data_(data), size_(size) {}
    void bytes(void *data, std::size_t size) override {
        if (at_ + size > size_) throw std::runtime_error("rollback state is too short");
        copier().copy(data, data_ + at_, size);
        at_ += size;
    }
private:
    const std::uint8_t *data_;
    std::size_t size_, at_ = 0;
};

class Writer : public state::Stream {
public:
    explicit Writer(std::uint8_t *out) : Stream(true), out_(out) {}
    void bytes(void *data, std::size_t size) override {
        if (at + size > kCapacity) throw std::runtime_error("rollback buffer too small");
        copier().copy(out_ + at, data, size);
        at += size;
    }
    std::size_t tell() const override { return at; }
    std::size_t at = 0;
private:
    std::uint8_t *out_;
};

std::array<Snapshot, kSlots> g_slots;
bool g_active = false, g_replaying = false;
std::atomic<bool> g_drawing{true};
bool g_save_all = false; // tests compare every step

// GekkoNet (third_party/GekkoNet) decides what is played, kept and gone back to. Its frame k is our step g_first + 1 + k.
constexpr int kWindow = 7;          // steps to run ahead of the other player's buttons, then wait
constexpr int kCheckEvery = 60;     // steps between comparing the two games
GekkoSession *g_session = nullptr;
struct Todo { GekkoGameEventType kind; std::uint64_t step; Input inputs[2]; bool replay; unsigned int *checksum; };
std::deque<Todo> g_todo;
std::array<std::array<Input, 2>, kInputs> g_used{};   // by step
bool g_online = false, g_bot = false, g_stress = false, g_running = false, g_loaded = false;
int g_me = 0, g_delay = 2;
std::uint32_t g_clock = 0;
std::uint64_t g_first = 0, g_sampled = 0;
double g_stalled_ms = 0;
std::atomic<std::uint16_t> g_host_buttons{0};
std::atomic<std::uint8_t> g_host_axes[4] = {0x80, 0x80, 0x80, 0x80};
std::FILE *g_log = nullptr;

// The checksum of a step is worked out beside the game; GekkoNet sends it kWindow + 1 steps later.
struct Check { std::uint64_t step = ~0ull; unsigned int *to = nullptr; std::thread thread; std::atomic<bool> done{false}; unsigned int value = 0; } g_check;
int g_unequal = 0, g_unequal_at = -1000;
std::vector<std::uint8_t> g_picture_pages(kRamSize >> 12);

struct Stats { double save = 0, load = 0, replay = 0, save_max = 0, load_max = 0, replay_max = 0; std::uint64_t saves = 0, loads = 0, replayed = 0, failed = 0; } g_stats;
Clock::time_point g_replay_start;

void finish_check(bool wait) {
    if (!g_check.thread.joinable() || (!wait && !g_check.done)) return;
    g_check.thread.join();
    *g_check.to = g_check.value;
    g_check.step = ~0ull;
}

Snapshot &slot(std::uint64_t frame) { return g_slots[frame % kSlots]; }

void save(std::uint64_t frame) {
    const auto t = Clock::now();
    Snapshot &s = slot(frame);
    if (g_check.step % kSlots == frame % kSlots) finish_check(true);   // it still reads this one
    if (!s.data) s.data.reset(new std::uint8_t[kCapacity]);
    s.sections.clear();
    Writer w(s.data.get());
    rollback_state(w, [&](const char *name) { s.sections.push_back({name, w.at}); });
    s.size = w.at;
    s.frame = frame;
    const double ms = since(t);
    g_stats.save += ms; g_stats.save_max = std::max(g_stats.save_max, ms); ++g_stats.saves;
}

bool try_save(std::uint64_t frame) {
    try { save(frame); return true; }
    catch (const std::exception &) { slot(frame).frame = ~0ull; ++g_stats.failed; return false; }   // e.g. a module is still starting
}

bool load(std::uint64_t frame) {
    const auto t = Clock::now();
    Snapshot &s = slot(frame);
    if (s.frame != frame) {
        std::fprintf(stderr, "[rollback] LOST: step %llu is not kept any more\n", static_cast<unsigned long long>(frame));
        return false;
    }
    Loader r(s.data.get(), s.size);
    rollback_state(r, [](const char *) {});
    rollback_loaded();
    const double ms = since(t);
    g_stats.load += ms; g_stats.load_max = std::max(g_stats.load_max, ms); ++g_stats.loads;
    return true;
}

std::uint64_t hash(const std::uint8_t *p, std::size_t n) {
    std::uint64_t h[4] = {1, 2, 3, 4};
    std::size_t i = 0;
    for (; i + 32 <= n; i += 32)
        for (int k = 0; k < 4; ++k) {
            std::uint64_t v;
            std::memcpy(&v, p + i + k * 8, 8);
            h[k] = (h[k] ^ v) * 0x9E3779B97F4A7C15ull;
            h[k] ^= h[k] >> 29;
        }
    for (; i < n; ++i) h[0] = (h[0] ^ p[i]) * 0x100000001B3ull;
    return h[0] ^ (h[1] * 3) ^ (h[2] * 5) ^ (h[3] * 7);
}

Input test_input(int player, std::uint64_t frame) {
    // a new choice every 7 steps, so guesses are wrong often
    std::uint64_t x = (frame / 7 + 1) * 0x9E3779B97F4A7C15ull + static_cast<std::uint64_t>(player) * 0xD1B54A32D192ED03ull;
    x ^= x >> 31; x *= 0xBF58476D1CE4E5B9ull; x ^= x >> 27;
    Input in;
    static const std::uint16_t kActions[8] = {0, 0x4000, 0x2000, 0x8000, 0x1000, 0x2000, 0x0800, 0x2000};
    static const std::uint16_t kMoves[6] = {0, 0x20, 0x80, 0x10, 0x40, 0x20};
    in.buttons = static_cast<std::uint16_t>(kActions[x & 7] | kMoves[(x >> 8) % 6]);
    return in;
}

Input host_input() {
    Input in;
    in.buttons = g_host_buttons.load(std::memory_order_relaxed);
    for (int a = 0; a < 4; ++a) {
        // a stick at rest trembles, and every change is a wrong guess on the other side: 16 positions are enough
        const int v = g_host_axes[a].load(std::memory_order_relaxed) - 0x80;
        in.axes[a] = static_cast<std::uint8_t>(std::abs(v) < 0x18 ? 0x80 : std::clamp(0x80 + (v >= 0 ? v + 8 : v - 8) / 16 * 16, 0, 255));
    }
    return in;
}

void check(std::uint64_t step, unsigned int *to) {
    const Snapshot &s = slot(step);
    if (s.frame != step) return;
    finish_check(true);
    std::size_t at = 0;
    for (const Section &p : s.sections) if (!std::strcmp(p.name, "ram")) at = p.at;
    g_check.step = step;
    g_check.to = to;
    g_check.done = false;
    g_check.thread = std::thread([ram = s.data.get() + at] {
        std::uint64_t sum = 0;
        for (std::size_t page = 0; page < g_picture_pages.size(); ++page)
            if (!g_picture_pages[page]) sum = sum * 31 + hash(ram + (page << 12), 4096);
        g_check.value = static_cast<unsigned int>(sum ^ (sum >> 32));
        g_check.done = true;
    });
}

// GekkoNet's first guess is all zeros, which must mean: nothing pressed, sticks at rest.
Input wire(Input in) { for (std::uint8_t &a : in.axes) a ^= 0x80; return in; }

char g_peer[] = "peer";
void adapter_send(GekkoNetAddress *, const char *data, int length) { net::send(data, static_cast<std::size_t>(length)); }
bool g_bye = false;
GekkoNetResult **adapter_receive(int *length) {
    static std::vector<GekkoNetResult *> out;
    out.clear();
    std::vector<std::uint8_t> d;
    bool bye = false;
    while (net::receive(d, bye)) {
        if (bye) { g_bye = true; continue; }
        auto *r = static_cast<GekkoNetResult *>(std::malloc(sizeof(GekkoNetResult)));
        r->addr.size = sizeof g_peer;
        r->addr.data = std::malloc(sizeof g_peer);
        std::memcpy(r->addr.data, g_peer, sizeof g_peer);
        r->data_len = static_cast<unsigned int>(d.size());
        r->data = std::malloc(d.size() + 1);
        std::memcpy(r->data, d.data(), d.size());
        out.push_back(r);
    }
    *length = static_cast<int>(out.size());
    return out.data();
}
GekkoNetAdapter g_adapter{adapter_send, adapter_receive, std::free};

bool start_session() {
    gekko_set_log_callback([](GekkoLogLevel level, const char *text) { if (level != GekkoLogInfo) std::fprintf(stderr, "[gekko] %s\n", text); });
    if (!gekko_create(&g_session, g_stress ? GekkoStressSession : GekkoGameSession)) return false;
    GekkoConfig c{};
    c.num_players = 2;
    c.max_input_prediction_window = kWindow;
    c.input_size = sizeof(Input);
    c.state_size = 4;                   // the real states are in g_slots
    c.desync_detection = true;
    c.check_distance = static_cast<unsigned int>(g_stress ? std::atoi(std::getenv("PS2_RB_TEST")) : 0);
    gekko_start(g_session, &c);
    if (!g_stress) {
        gekko_net_adapter_set(g_session, &g_adapter);
        gekko_set_disconnect_timeout(g_session, 60000);   // opening the graphics takes a while at first
    }
    GekkoNetAddress peer{g_peer, sizeof g_peer};
    for (int p = 0; p < 2; ++p) {
        const bool local = g_stress || p == g_me;
        if (gekko_add_actor(g_session, local ? GekkoLocalPlayer : GekkoRemotePlayer, local ? nullptr : &peer) != p) return false;
        if (local && !g_stress) gekko_set_local_delay(g_session, p, static_cast<unsigned char>(g_delay));
    }
    return true;
}

void held(double ms) { if (g_options.on_held) g_options.on_held(ms); }

void log_sure(std::uint64_t frame) {
    const Snapshot &s = slot(frame);
    if (!g_log || s.frame != frame) return;
    std::fprintf(g_log, "%llu", static_cast<unsigned long long>(frame));
    for (std::size_t i = 0; i < s.sections.size(); ++i) {
        const std::size_t end = i + 1 < s.sections.size() ? s.sections[i + 1].at : s.size;
        std::fprintf(g_log, " %s:%016llX", s.sections[i].name, static_cast<unsigned long long>(hash(s.data.get() + s.sections[i].at, end - s.sections[i].at)));
    }
    std::fputc('\n', g_log);
    if (const char *at = std::getenv("PS2_RB_DUMP"); at && std::strtoull(at, nullptr, 10) == frame) {
        for (const Section &p : s.sections) std::fprintf(stderr, "[rollback] part %s at %zu\n", p.name, p.at);
        if (std::FILE *f = std::fopen((std::string(std::getenv("PS2_RB_LOG")) + ".state").c_str(), "wb")) {
            std::fwrite(s.data.get(), 1, s.size, f);
            std::fclose(f);
        }
    }
}

}

bool active() { return g_active; }
bool replaying() { return g_replaying; }
bool drawing() { return g_drawing.load(std::memory_order_relaxed); }

bool online() { return g_online; }
std::time_t clock() { return g_online ? static_cast<std::time_t>(g_clock + frame_count() / 60) : std::time(nullptr); }
void host_buttons(int pad, std::uint16_t pressed) { if (pad == 0) g_host_buttons = pressed; }
void host_axis(int pad, int axis, std::uint8_t value) { if (pad == 0 && axis >= 0 && axis < 4) g_host_axes[axis] = value; }

void note_picture(const void *at, std::size_t size) {
    if (!g_online) return;
    const auto *p = static_cast<const std::uint8_t *>(at);
    if (p < g_ram || p >= g_ram + kRamSize) return;
    const std::size_t first = static_cast<std::size_t>(p - g_ram);
    for (std::size_t page = first >> 12; page <= (first + size - 1) >> 12 && page < g_picture_pages.size(); ++page) g_picture_pages[page] = 1;
}

bool connect(const std::string &spec, const std::string &program, std::string &why) {
    const auto read = [](const std::string &path) {
        std::ifstream in(path, std::ios::binary);
        return std::vector<std::uint8_t>{std::istreambuf_iterator<char>(in), {}};
    };
    // version.txt: written by the build from the sources; without it the program itself is compared
    const auto slash = program.find_last_of("/\\");
    std::vector<std::uint8_t> self = read((slash == std::string::npos ? std::string() : program.substr(0, slash + 1)) + "version.txt");
    if (self.empty()) self = read(program);
    if (self.empty()) self = read(program + ".exe");
    if (self.empty()) { why = "the game program could not be read"; return false; }
    std::vector<std::uint8_t> card = read(g_options.memcard_path);
    if (card.empty()) { why = "there is no memory card yet: play once offline first"; return false; }
    if (const char *d = std::getenv("PS2_ONLINE_DELAY")) g_delay = std::clamp(std::atoi(d), 0, 8);
    net::Start start;
    if (!net::connect(spec, hash(self.data(), self.size()), card, g_delay, start, why)) return false;
    const std::string copy = g_options.memcard_path + (start.player ? ".online2" : ".online1");
    std::ofstream out(copy, std::ios::binary | std::ios::trunc);
    out.write(reinterpret_cast<const char *>(card.data()), static_cast<std::streamsize>(card.size()));
    out.close();
    if (!out) { why = "the online memory card could not be written"; return false; }
    g_options.memcard_path = copy;
    g_me = start.player;
    g_delay = start.delay;
    g_clock = start.time;
    g_online = true;
    return true;
}

void init() {
    g_stress = !g_online && std::getenv("PS2_RB_TEST") != nullptr;
    if (!g_online && !g_stress) return;
    g_active = true;
    g_bot = std::getenv("PS2_RB_BOT") != nullptr;
    g_save_all = std::getenv("PS2_RB_LOG") != nullptr;
    if (g_save_all) g_log = std::fopen(std::getenv("PS2_RB_LOG"), "w");
    // before step 300 nobody can do anything, and the console's modules are still starting
    g_first = std::max<std::uint64_t>(frame_count(), 300);
    rollback_plug_in();
    if (!start_session()) halt("online: the session could not be started");
    else if (frame_count()) step();    // from a saved state: it is the first step
}

void apply_inputs(std::uint64_t frame) {
    static const std::array<Input, 2> nothing{};
    const auto &in = frame > g_first ? g_used[frame % kInputs] : nothing;
    for (int p = 0; p < 2; ++p) rollback_pad(p, in[p]);
}

namespace {

void over(const char *why) { g_todo.clear(); halt(why); }

// Hands in this PC's buttons and asks GekkoNet what to do, until there is something to play. False when the match is over.
bool ask(std::uint64_t now) {
    if (now != g_sampled) {
        g_sampled = now;
        const float ahead = g_running && g_online ? gekko_frames_ahead(g_session) : 0.0f;
        if (ahead > 0.75f) {               // the one in front lets the other catch up, a little each step
            const double ms = std::min(2.0, ahead - 0.5);
            std::this_thread::sleep_for(std::chrono::microseconds(static_cast<int>(ms * 1000)));
            held(ms);
        }
        for (int p = 0; p < 2; ++p) {
            if (g_online && p != g_me) continue;
            Input in = wire(g_stress || g_bot ? test_input(p, now) : host_input());
            gekko_add_local_input(g_session, p, &in);
        }
        if (g_online && now % 600 == 0) {
            GekkoNetworkStats n{};
            GekkoRollbackStats r{};
            gekko_network_stats(g_session, 1 - g_me, &n);
            gekko_rollback_stats(g_session, &r);
            std::fprintf(stderr, "[online] step %llu, ping %.0f ms, %s, %u times back (%.1f steps, most %u), waited %.0f ms, ahead %.1f\n", static_cast<unsigned long long>(now), n.avg_ping,
                         net::route(), r.total_count, r.avg_frames, r.max_frames, g_stalled_ms, ahead);
        }
    }
    const auto t = Clock::now();
    for (;;) {
        finish_check(g_check.step != ~0ull && now >= g_check.step + kWindow);
        int count = 0;
        GekkoGameEvent **events = gekko_update_session(g_session, &count);
        for (int i = 0; i < count; ++i) {
            const GekkoGameEvent &e = *events[i];
            Todo d{e.type, 0, {}, false, nullptr};
            if (e.type == GekkoAdvanceEvent) {
                d.step = g_first + 1 + static_cast<std::uint64_t>(e.data.adv.frame);
                d.replay = e.data.adv.rolling_back;
                std::memcpy(d.inputs, e.data.adv.inputs, sizeof d.inputs);
                for (Input &in : d.inputs) in = wire(in);
            } else if (e.type == GekkoSaveEvent) {
                d.step = g_first + static_cast<std::uint64_t>(e.data.save.frame + 1);
                d.checksum = e.data.save.checksum;
                *e.data.save.state_len = 4;
            } else if (e.type == GekkoLoadEvent) d.step = g_first + static_cast<std::uint64_t>(e.data.load.frame + 1);
            else continue;
            g_todo.push_back(d);
        }
        GekkoSessionEvent **news = gekko_session_events(g_session, &count);
        for (int i = 0; i < count; ++i) {
            if (news[i]->type == GekkoSessionStarted) {
                g_running = true;
                if (g_online) gekko_set_disconnect_timeout(g_session, 8000);
                std::fprintf(stderr, "[online] the match has started\n");
            } else if (news[i]->type == GekkoPlayerDisconnected) { over("online: the connection was lost"); return false; }
            else if (news[i]->type == GekkoDesyncDetected) {
                const int frame = news[i]->data.desynced.frame;
                std::fprintf(stderr, "[online] step %llu differs\n", static_cast<unsigned long long>(g_first + 1 + static_cast<std::uint64_t>(frame)));
                g_unequal = frame - g_unequal_at <= kCheckEvery ? g_unequal + 1 : 1;   // one alone can be a picture page
                g_unequal_at = frame;
                if (g_unequal >= 3) { over("online: the two games no longer match"); return false; }
            }
        }
        if (g_bye) { over("online: the other player left"); return false; }
        if (!g_todo.empty()) break;
        if (!g_running && since(t) > 60000) { over("online: the other player does not answer"); return false; }
        std::this_thread::sleep_for(std::chrono::microseconds(500));
    }
    if (const double ms = since(t); ms > 1.0 && g_online) { g_stalled_ms += ms; held(ms); }
    return true;
}

int plays_left() { return static_cast<int>(std::count_if(g_todo.begin(), g_todo.end(), [](const Todo &t) { return t.kind == GekkoAdvanceEvent; })); }

void replay_ends() {
    if (!g_replaying) return;
    if (!g_drawing) { rollback_sync(); g_drawing = true; }
    g_replaying = false;
    const double ms = since(g_replay_start);
    g_stats.replay += ms; g_stats.replay_max = std::max(g_stats.replay_max, ms);
}

bool go_back(std::uint64_t to) {
    // not every replayed step is kept: from the newest one before it, the way there is played again with the buttons it had
    std::uint64_t from = to;
    while (slot(from).frame != from && from > g_first && from + kSlots > to) --from;
    if (!load(from)) { over("online: a step to go back to is missing"); return false; }
    for (Snapshot &s : g_slots) if (s.frame != ~0ull && s.frame > to) s.frame = ~0ull;   // from the wrong past
    for (std::uint64_t f = to; f > from; --f) {
        const auto &in = g_used[f % kInputs];
        g_todo.push_front({GekkoAdvanceEvent, f, {in[0], in[1]}, true, nullptr});
    }
    if (!g_replaying) g_replay_start = Clock::now();
    g_replaying = g_loaded = true;
    g_drawing = plays_left() <= 3;
    return true;
}

void keep(const Todo &t, std::uint64_t now) {
    if (t.step != now) { over("online: steps out of order"); return; }
    const bool compare = g_stress || (now > g_first && (now - g_first - 1) % kCheckEvery == 0);
    // While replaying, the first step (it is settled) and the last one are enough.
    const bool last = std::none_of(g_todo.begin(), g_todo.end(), [](const Todo &x) { return x.kind == GekkoAdvanceEvent && x.replay; });
    const bool wanted = !g_replaying || g_save_all || compare || g_loaded || last;
    g_loaded = false;
    if (t.checksum) *t.checksum = 0;
    if (wanted && try_save(now) && compare) check(now, t.checksum);
    if (g_stress) finish_check(true);   // the stress session compares at once
}

}

void step() {
    for (;;) {
        const std::uint64_t now = frame_count();
        if (now < g_first || halted()) return;
        if (g_todo.empty()) {
            replay_ends();
            if (!ask(now)) return;
        }
        const Todo t = g_todo.front();
        g_todo.pop_front();
        if (t.kind == GekkoSaveEvent) keep(t, now);
        else if (t.kind == GekkoLoadEvent) { if (!go_back(t.step)) return; }
        else {
            if (t.step != now + 1) { over("online: steps out of order"); return; }
            if (!t.replay) {
                replay_ends();
                if (g_log && now > g_first + kWindow + 1) log_sure(now - kWindow - 1);   // these cannot change any more
            } else {
                ++g_stats.replayed;
                if (!g_drawing && plays_left() <= 2) { rollback_sync(); g_drawing = true; }
            }
            g_used[t.step % kInputs] = {t.inputs[0], t.inputs[1]};
            return;     // the main loop plays it
        }
    }
}

void report() {
    if (g_online) net::bye();
    if (!g_active) return;
    finish_check(true);
    if (g_stats.saves)
        std::fprintf(stderr, "[rollback] state %.1f MB | save %.2f ms (max %.2f) | %llu times back, load %.2f ms (max %.2f) | %llu steps again, %.2f ms each, longest %.1f ms | not kept: %llu\n",
                     static_cast<double>(slot(frame_count()).size) / 1048576.0, g_stats.save / static_cast<double>(g_stats.saves), g_stats.save_max, static_cast<unsigned long long>(g_stats.loads),
                     g_stats.loads ? g_stats.load / static_cast<double>(g_stats.loads) : 0.0, g_stats.load_max, static_cast<unsigned long long>(g_stats.replayed),
                     g_stats.replayed ? g_stats.replay / static_cast<double>(g_stats.replayed) : 0.0, g_stats.replay_max, static_cast<unsigned long long>(g_stats.failed));
    if (g_log) std::fclose(g_log);
    g_log = nullptr;
    if (g_session) gekko_destroy(&g_session);
}

}
