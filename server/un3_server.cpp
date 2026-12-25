// Brings two players of the same room together, and passes their packets on when they cannot reach each other directly.
// It never sees game data: only button presses, and player 1's memory card on its way to player 2.
#include <algorithm>
#include <chrono>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <map>
#include <random>
#include <string>

#ifdef _WIN32
#include <winsock2.h>
#include <ws2tcpip.h>
#else
#include <arpa/inet.h>
#include <netinet/in.h>
#include <sys/socket.h>
#include <sys/time.h>
#endif

using Clock = std::chrono::steady_clock;
using Key = std::uint64_t;
constexpr double kBurst = 3000, kPerSecond = 600;
constexpr int kRoomsPerAddress = 8;
struct Room {
    sockaddr_in who[2]{};
    int count = 0;
    std::uint32_t session = 0;
    Clock::time_point used[2];
    // packets a player may still have passed on; a match needs about 120 a second, the memory card at its start some more
    double left[2] = {kBurst, kBurst};
};

static Key key(const sockaddr_in &a) { return (static_cast<Key>(a.sin_addr.s_addr) << 16) | a.sin_port; }

int main(int argc, char **argv) {
    const int port = argc > 1 ? std::atoi(argv[1]) : 47733;
#ifdef _WIN32
    WSADATA w; WSAStartup(MAKEWORD(2, 2), &w);
#endif
    const auto s = ::socket(AF_INET, SOCK_DGRAM, 0);
    sockaddr_in me{};
    me.sin_family = AF_INET; me.sin_addr.s_addr = htonl(INADDR_ANY); me.sin_port = htons(static_cast<std::uint16_t>(port));
    if (::bind(s, reinterpret_cast<sockaddr *>(&me), sizeof me) != 0) { std::fprintf(stderr, "port %d is in use\n", port); return 1; }
#ifdef _WIN32
    DWORD wait = 1000;
#else
    timeval wait{1, 0};
#endif
    ::setsockopt(s, SOL_SOCKET, SO_RCVTIMEO, reinterpret_cast<const char *>(&wait), sizeof wait);
    std::printf("un3 server, UDP port %d\n", port); std::fflush(stdout);
    std::map<std::string, Room> rooms;
    std::map<Key, std::string> where;
    std::map<std::uint32_t, int> places;    // by internet address: how many places in rooms it has taken
    const auto leave = [&](const sockaddr_in &a) {
        where.erase(key(a));
        const auto p = places.find(a.sin_addr.s_addr);
        if (p != places.end() && --p->second <= 0) places.erase(p);
    };
    std::random_device dice;
    auto cleaned = Clock::now();
    constexpr std::size_t kMaxRooms = 2000;
    for (;;) {
        unsigned char b[2048];
        sockaddr_in from{};
        socklen_t size = sizeof from;
        const auto n = ::recvfrom(s, reinterpret_cast<char *>(b), sizeof b, 0, reinterpret_cast<sockaddr *>(&from), &size);
        const auto now = Clock::now();
        if (now - cleaned > std::chrono::seconds(5)) {
            cleaned = now;
            for (auto it = rooms.begin(); it != rooms.end();) {
                Room &r = it->second;
                bool old = false;      // a room ends when either of its players has been quiet for 30 seconds
                for (int i = 0; i < r.count; ++i) old = old || now - r.used[i] > std::chrono::seconds(30);
                if (!old) { ++it; continue; }
                for (int i = 0; i < r.count; ++i) leave(r.who[i]);
                it = rooms.erase(it);
            }
        }
        if (n < 5 || std::memcmp(b, "U3S1", 4) != 0) continue;
        const auto answer = [&](const sockaddr_in &a, const void *d, std::size_t len) {
            ::sendto(s, static_cast<const char *>(d), static_cast<int>(len), 0, reinterpret_cast<const sockaddr *>(&a), sizeof a);
        };
        if (b[4] == 'R') {
            const auto at = where.find(key(from));
            if (at == where.end()) continue;
            Room &r = rooms[at->second];
            const int i = key(r.who[0]) == key(from) ? 0 : 1;
            r.left[i] = std::min(kBurst, r.left[i] + kPerSecond * std::chrono::duration<double>(now - r.used[i]).count());
            r.used[i] = now;
            if (r.left[i] < 1 || n > 1500) continue;
            r.left[i] -= 1;
            if (r.count == 2) answer(r.who[1 - i], b + 5, static_cast<std::size_t>(n) - 5);
        } else if (b[4] == 'J' && n >= 21) {
            const std::string name(reinterpret_cast<char *>(b + 5), 16);
            const auto known = where.find(key(from));
            if (known != where.end() && known->second != name) continue;
            if (known == where.end()) {
                const auto p = places.find(from.sin_addr.s_addr);
                if ((p != places.end() && p->second >= kRoomsPerAddress) || (!rooms.count(name) && rooms.size() >= kMaxRooms)) continue;
            }
            Room &r = rooms[name];
            int i = 0;
            while (i < r.count && key(r.who[i]) != key(from)) ++i;
            if (i == r.count) {
                if (r.count == 2) { answer(from, "U3S1F", 5); continue; }
                r.who[r.count++] = from;
                where[key(from)] = name;
                ++places[from.sin_addr.s_addr];
                if (r.count == 2) { r.session = dice() | 1u; std::printf("a room is full, %zu open\n", rooms.size()); std::fflush(stdout); }
            }
            r.left[i] = std::min(kBurst, r.left[i] + kPerSecond * (r.used[i].time_since_epoch().count() ? std::chrono::duration<double>(now - r.used[i]).count() : 0.0));
            r.used[i] = now;
            if (r.count < 2) { answer(from, "U3S1W", 5); continue; }
            for (int k = 0; k < 2; ++k) {
                unsigned char p[16] = {'U', '3', 'S', '1', 'P', static_cast<unsigned char>(k)};
                std::memcpy(p + 6, &r.session, 4);
                std::memcpy(p + 10, &r.who[1 - k].sin_addr.s_addr, 4);
                std::memcpy(p + 14, &r.who[1 - k].sin_port, 2);
                answer(r.who[k], p, sizeof p);
            }
        }
    }
}
