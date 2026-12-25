#include "rollback_net.hpp"
#include "rollback_steam.hpp"

#include <algorithm>
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <deque>
#include <random>
#include <thread>

#include <zlib.h>

#ifdef _WIN32
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <winsock2.h>
#include <ws2tcpip.h>
#else
#include <arpa/inet.h>
#include <fcntl.h>
#include <netdb.h>
#include <netinet/in.h>
#include <sys/socket.h>
#include <unistd.h>
#define SOCKET int
#define INVALID_SOCKET (-1)
#define closesocket close
#endif

namespace ps2::rollback::net {
namespace {

using Clock = std::chrono::steady_clock;
const Clock::time_point g_zero = Clock::now();
double now_ms() { return std::chrono::duration<double, std::milli>(Clock::now() - g_zero).count(); }

constexpr char kPeer[4] = {'U', '3', 'P', '1'}, kServer[4] = {'U', '3', 'S', '1'};
constexpr std::size_t kChunk = 1000, kMaxPacket = 1400;
constexpr std::uint32_t kMaxCard = 9u << 20;

SOCKET g_socket = INVALID_SOCKET;
sockaddr_in g_server{}, g_direct{};
bool g_steam = false, g_has_server = false, g_has_direct = false, g_direct_heard = false;
std::uint32_t g_session = 0;
double g_last_heard = 0;

// tests: PS2_NET_LAG=ms one way, PS2_NET_JITTER=ms, PS2_NET_LOSS=percent
struct Late { double at; std::vector<std::uint8_t> data; sockaddr_in from; };
std::deque<Late> g_late;
double env(const char *name) { const char *e = std::getenv(name); return e ? std::atof(e) : 0.0; }

struct Out {
    std::vector<std::uint8_t> d;
    explicit Out(char type) { d.insert(d.end(), kPeer, kPeer + 4); put(g_session); d.push_back(static_cast<std::uint8_t>(type)); }
    template <typename T> void put(T v) { const auto *p = reinterpret_cast<const std::uint8_t *>(&v); d.insert(d.end(), p, p + sizeof v); }
    void raw(const void *v, std::size_t n) { const auto *p = static_cast<const std::uint8_t *>(v); d.insert(d.end(), p, p + n); }
};
struct In {
    const std::uint8_t *p, *end;
    bool ok = true;
    template <typename T> T get() { T v{}; if (static_cast<std::size_t>(end - p) < sizeof v) { ok = false; return v; } std::memcpy(&v, p, sizeof v); p += sizeof v; return v; }
};

void to(const sockaddr_in &a, const std::vector<std::uint8_t> &d) {
    ::sendto(g_socket, reinterpret_cast<const char *>(d.data()), static_cast<int>(d.size()), 0, reinterpret_cast<const sockaddr *>(&a), sizeof a);
}

void to_peer(const Out &o, bool both = false) {
    if (g_steam) { steam::send(o.d.data(), o.d.size()); return; }
    if (g_has_direct && (g_direct_heard || both || !g_has_server)) to(g_direct, o.d);
    if (g_has_server && (!g_direct_heard || both)) {
        std::vector<std::uint8_t> d(kServer, kServer + 4);
        d.push_back('R');
        d.insert(d.end(), o.d.begin(), o.d.end());
        to(g_server, d);
    }
}

bool same(const sockaddr_in &a, const sockaddr_in &b) { return a.sin_addr.s_addr == b.sin_addr.s_addr && a.sin_port == b.sin_port; }

bool raw_receive(std::vector<std::uint8_t> &data, sockaddr_in &from) {
    static const double lag = env("PS2_NET_LAG"), jitter = env("PS2_NET_JITTER"), loss = env("PS2_NET_LOSS");
    static std::mt19937 dice{std::random_device{}()};
    for (;;) {
        std::vector<std::uint8_t> got;
        if (g_steam) {
            if (!steam::receive(got)) break;
        } else {
            std::uint8_t buffer[2048];
            socklen_t size = sizeof from;
            const auto n = ::recvfrom(g_socket, reinterpret_cast<char *>(buffer), sizeof buffer, 0, reinterpret_cast<sockaddr *>(&from), &size);
            if (n < 0) {
#ifdef _WIN32
                if (WSAGetLastError() == WSAECONNRESET) continue;  // an earlier packet found nobody there
#endif
                break;
            }
            got.assign(buffer, buffer + n);
        }
        if (lag <= 0 && jitter <= 0 && loss <= 0) { data = std::move(got); return true; }
        if (dice() % 10000 < loss * 100) continue;
        const double at = now_ms() + lag + (jitter > 0 ? jitter * (dice() % 1000) / 1000.0 : 0.0);
        g_late.push_back({at, std::move(got), from});
    }
    auto it = std::min_element(g_late.begin(), g_late.end(), [](const Late &a, const Late &b) { return a.at < b.at; });
    if (it == g_late.end() || it->at > now_ms()) return false;
    data = std::move(it->data);
    from = it->from;
    g_late.erase(it);
    return true;
}

// The next packet of the other player, or of the server (server = true, from its type on).
bool packet(std::vector<std::uint8_t> &data, bool &server) {
    sockaddr_in from{};
    while (raw_receive(data, from)) {
        const bool from_server = g_has_server && same(from, g_server);
        if (data.size() >= 5 && !std::memcmp(data.data(), kServer, 4)) {
            if (!from_server) continue;
            data.erase(data.begin(), data.begin() + 4);
            server = true;
            return true;
        }
        std::uint32_t session;
        if (data.size() < 9 || std::memcmp(data.data(), kPeer, 4) != 0) continue;
        std::memcpy(&session, data.data() + 4, 4);
        if (session != g_session) continue;
        if (!from_server && !g_steam) {
            if (!g_direct_heard) std::fprintf(stderr, "[online] direct connection\n");
            g_direct = from;
            g_has_direct = g_direct_heard = true;
        }
        g_last_heard = now_ms();
        data.erase(data.begin(), data.begin() + 8);
        server = false;
        return true;
    }
    return false;
}

bool resolve(const std::string &text, sockaddr_in &out) {
    const auto colon = text.rfind(':');
    if (colon == std::string::npos) return false;
    addrinfo hints{}, *found = nullptr;
    hints.ai_family = AF_INET;
    hints.ai_socktype = SOCK_DGRAM;
    if (::getaddrinfo(text.substr(0, colon).c_str(), text.substr(colon + 1).c_str(), &hints, &found) != 0 || !found) return false;
    std::memcpy(&out, found->ai_addr, sizeof out);
    ::freeaddrinfo(found);
    return true;
}

std::string part(const std::string &spec, const std::string &key) {
    std::size_t at = 0;
    while (at < spec.size()) {
        const std::size_t end = std::min(spec.find(';', at), spec.size());
        if (spec.compare(at, key.size() + 1, key + "=") == 0) return spec.substr(at + key.size() + 1, end - at - key.size() - 1);
        at = end + 1;
    }
    return {};
}

bool open_socket(int port) {
#ifdef _WIN32
    static const bool started = [] { WSADATA d; return WSAStartup(MAKEWORD(2, 2), &d) == 0; }();
    if (!started) return false;
#endif
    g_socket = ::socket(AF_INET, SOCK_DGRAM, 0);
    if (g_socket == INVALID_SOCKET) return false;
    sockaddr_in a{};
    a.sin_family = AF_INET;
    a.sin_addr.s_addr = htonl(INADDR_ANY);
    a.sin_port = htons(static_cast<std::uint16_t>(port));
    if (::bind(g_socket, reinterpret_cast<const sockaddr *>(&a), sizeof a) != 0) return false;
    int size = 1 << 20;
    ::setsockopt(g_socket, SOL_SOCKET, SO_RCVBUF, reinterpret_cast<const char *>(&size), sizeof size);
#ifdef _WIN32
    u_long on = 1;
    ::ioctlsocket(g_socket, FIONBIO, &on);
#else
    ::fcntl(g_socket, F_SETFL, O_NONBLOCK);
#endif
    return true;
}

void nap() { std::this_thread::sleep_for(std::chrono::milliseconds(2)); }

}

bool connect(const std::string &spec, std::uint64_t version, std::vector<std::uint8_t> &card, int delay, Start &start, std::string &why) {
    const std::string server = part(spec, "server"), host = part(spec, "host"), join = part(spec, "join");
    std::string room = part(spec, "room");
    g_steam = !part(spec, "steam").empty();
    if (!g_steam && !open_socket(host.empty() ? 0 : std::atoi(host.c_str()))) { why = "the network port could not be opened"; return false; }
    std::vector<std::uint8_t> d;
    bool from_server = false;
    if (g_steam) {
        if (!steam::pair(room, start.player, g_session, why)) return false;
    } else if (!server.empty()) {
        if (!resolve(server, g_server)) { why = "the server address was not found"; return false; }
        g_has_server = true;
        room.resize(16);
        std::fprintf(stderr, "[online] asking the server for room %s\n", room.c_str());
        double asked = -1e9, answered = now_ms();
        for (bool paired = false, waiting = false; !paired; nap()) {
            if (now_ms() - asked > 500) {
                asked = now_ms();
                std::vector<std::uint8_t> j(kServer, kServer + 4);
                j.push_back('J');
                j.insert(j.end(), room.begin(), room.end());
                to(g_server, j);
            }
            if (now_ms() - answered > 8000) { why = "the server does not answer"; return false; }
            while (!paired && packet(d, from_server)) {
                if (!from_server) continue;
                answered = now_ms();
                if (d[0] == 'F') { why = "that room already has two players"; return false; }
                if (d[0] == 'W' && !waiting) { waiting = true; std::fprintf(stderr, "[online] waiting for the other player\n"); }
                if (d[0] == 'P' && d.size() >= 12) {
                    start.player = d[1] ? 1 : 0;
                    std::memcpy(&g_session, &d[2], 4);
                    g_direct.sin_family = AF_INET;
                    std::memcpy(&g_direct.sin_addr.s_addr, &d[6], 4);
                    std::memcpy(&g_direct.sin_port, &d[10], 2);
                    g_has_direct = paired = true;
                }
            }
        }
    } else if (!host.empty()) {
        start.player = 0;
        std::fprintf(stderr, "[online] waiting for the other player on port %s\n", host.c_str());
    } else if (!join.empty()) {
        if (!resolve(join, g_direct)) { why = "the address was not found"; return false; }
        start.player = 1;
        g_has_direct = true;
        std::fprintf(stderr, "[online] calling %s\n", join.c_str());
    } else { why = "no server or address was given"; return false; }

    // Hello both ways: opens the routers and compares versions.
    const double began = now_ms();
    double sent = -1e9;
    bool heard = false, known = false;
    if (std::getenv("PS2_NET_RELAY")) g_has_direct = false;   // test: only through the server
    for (; !known; nap()) {
        if (now_ms() - sent > 100) {
            sent = now_ms();
            if (g_steam || g_has_direct || g_has_server) {
                Out o('H');
                o.put(version);
                o.put<std::uint8_t>(heard);
                to_peer(o, true);
            }
        }
        if ((g_steam || g_has_server || !join.empty()) && now_ms() - began > (g_steam ? 40000 : 20000)) { why = "the other player does not answer"; return false; }
        while (packet(d, from_server)) {
            if (from_server) continue;
            In in{d.data(), d.data() + d.size()};
            const char type = in.get<char>();
            if (type == 'H') {
                if (in.get<std::uint64_t>() != version) {
                    Out o('H'); o.put(version); o.put<std::uint8_t>(1); to_peer(o, true);
                    why = "the two games are not the same version";
                    return false;
                }
                heard = true;
                if (in.get<std::uint8_t>()) known = true;
            } else if (heard) known = true;
        }
    }
    // the other one may still be waiting for our answer
    for (int i = 0; i < 3; ++i) { Out o('H'); o.put(version); o.put<std::uint8_t>(1); to_peer(o, true); }
    std::fprintf(stderr, "[online] connected as player %d, %s\n", start.player + 1, g_steam ? "through Steam" : g_direct_heard ? "directly" : "through the server");
    if (g_steam) steam::leave_room();

    // Player 1's memory card, then the start signal.
    g_last_heard = now_ms();
    if (start.player == 0) {
        uLongf size = compressBound(static_cast<uLong>(card.size()));
        std::vector<std::uint8_t> packed(size);
        if (compress2(packed.data(), &size, card.data(), static_cast<uLong>(card.size()), 6) != Z_OK) { why = "the memory card could not be packed"; return false; }
        packed.resize(size);
        // Every piece is confirmed by itself, so late or lost ones only cost themselves.
        const std::size_t pieces = (packed.size() + kChunk - 1) / kChunk;
        std::fprintf(stderr, "[online] sending the memory card, %zu KB\n", packed.size() >> 10);
        std::vector<double> given(pieces, -1e9);
        std::vector<bool> there(pieces, false);
        std::size_t first = 0;
        while (first < pieces) {
            int burst = 0;
            for (std::size_t i = first; i < pieces && i < first + 256 && burst < 6; ++i) {
                if (there[i] || now_ms() - given[i] < 400) continue;
                given[i] = now_ms();
                ++burst;
                Out o('C');
                o.put(static_cast<std::uint32_t>(card.size()));
                o.put(static_cast<std::uint32_t>(packed.size()));
                o.put(static_cast<std::uint32_t>(i));
                o.raw(packed.data() + i * kChunk, std::min(kChunk, packed.size() - i * kChunk));
                to_peer(o);
            }
            nap();
            while (packet(d, from_server)) {
                if (from_server) continue;
                In in{d.data(), d.data() + d.size()};
                const char type = in.get<char>();
                if (type == 'c') { const std::uint32_t at = in.get<std::uint32_t>(); if (in.ok && at < pieces) there[at] = true; }
                else if (type == 'H') { Out o('H'); o.put(version); o.put<std::uint8_t>(1); to_peer(o); }
            }
            while (first < pieces && there[first]) ++first;
            if (silence_ms() > 10000) { why = "the connection was lost"; return false; }
        }
        start.time = static_cast<std::uint32_t>(std::chrono::system_clock::to_time_t(std::chrono::system_clock::now()));
        start.delay = delay;
        for (bool ready = false; !ready; nap()) {
            if (now_ms() - sent > 50) { sent = now_ms(); Out o('S'); o.put(start.time); o.put<std::uint8_t>(static_cast<std::uint8_t>(delay)); to_peer(o); }
            while (!ready && packet(d, from_server)) ready = !from_server && (d[0] == 's' || d[0] == 'G');
            if (silence_ms() > 10000) { why = "the connection was lost"; return false; }
        }
    } else {
        std::vector<std::uint8_t> packed;
        std::vector<bool> there;
        std::size_t missing = 1;
        std::uint32_t raw = 0, total = 0;
        for (bool ready = false; !ready; nap()) {
            while (!ready && packet(d, from_server)) {
                if (from_server) continue;
                In in{d.data(), d.data() + d.size()};
                const char type = in.get<char>();
                if (type == 'H') { Out o('H'); o.put(version); o.put<std::uint8_t>(1); to_peer(o); }
                else if (type == 'C') {
                    const std::uint32_t r = in.get<std::uint32_t>(), t = in.get<std::uint32_t>(), at = in.get<std::uint32_t>();
                    const std::size_t n = static_cast<std::size_t>(in.end - in.p);
                    if (!in.ok || !r || r > kMaxCard || t > kMaxCard || !t || (total && (t != total || r != raw))) continue;
                    if (!total) {
                        raw = r; total = t;
                        packed.resize(total);
                        there.assign((total + kChunk - 1) / kChunk, false);
                        missing = there.size();
                    }
                    if (at >= there.size() || n != std::min(kChunk, total - at * kChunk)) continue;
                    if (!there[at]) { there[at] = true; --missing; std::memcpy(packed.data() + at * kChunk, in.p, n); }
                    Out o('c'); o.put(at); to_peer(o);
                } else if (type == 'S' && total && !missing) {
                    start.time = in.get<std::uint32_t>();
                    start.delay = std::clamp<int>(in.get<std::uint8_t>(), 0, 8);
                    ready = in.ok;
                }
            }
            if (silence_ms() > 10000) { why = "the connection was lost"; return false; }
        }
        card.assign(raw, 0);
        uLongf size = raw;
        if (uncompress(card.data(), &size, packed.data(), static_cast<uLong>(packed.size())) != Z_OK || size != raw) { why = "the memory card arrived damaged"; return false; }
        for (int i = 0; i < 3; ++i) to_peer(Out('s'));
    }
    std::fprintf(stderr, "[online] both ready, input delay %d\n", start.delay);
    return true;
}

void send(const void *data, std::size_t size) {
    Out o('G');
    o.raw(data, size);
    to_peer(o);
}

bool receive(std::vector<std::uint8_t> &data, bool &bye) {
    bool server = false;
    bye = false;
    while (packet(data, server)) {
        if (server || data.empty()) continue;
        if (data[0] == 'S') { to_peer(Out('s')); continue; }   // our answer got lost
        if (data[0] == 'B') { bye = true; return true; }
        if (data[0] != 'G') continue;
        data.erase(data.begin());
        return true;
    }
    return false;
}

void bye() {
    if (g_steam || g_socket != INVALID_SOCKET) for (int i = 0; i < 3; ++i) to_peer(Out('B'), true);
    if (g_steam) steam::close();
    g_steam = false;
}
double silence_ms() { return now_ms() - g_last_heard; }
const char *route() { return g_steam ? "steam" : g_direct_heard ? "direct" : "server"; }

}
