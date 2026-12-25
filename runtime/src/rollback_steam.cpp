#include "rollback_steam.hpp"

#ifdef PS2_STEAM

#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>

#include "steam/steam_api_flat.h"

#include <algorithm>
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <thread>

namespace ps2::rollback::steam {
namespace {

// The library is only loaded for an online match, so the game itself runs without Steam.
#define UN3_STEAM(X) \
    X(SteamAPI_InitFlat) X(SteamAPI_Shutdown) X(SteamAPI_RunCallbacks) \
    X(SteamAPI_SteamUser_v023) X(SteamAPI_SteamUtils_v011) X(SteamAPI_SteamMatchmaking_v009) \
    X(SteamAPI_SteamNetworkingMessages_SteamAPI_v002) X(SteamAPI_SteamNetworkingUtils_SteamAPI_v004) \
    X(SteamAPI_ISteamUser_BLoggedOn) X(SteamAPI_ISteamUser_GetSteamID) \
    X(SteamAPI_ISteamUtils_IsAPICallCompleted) X(SteamAPI_ISteamUtils_GetAPICallResult) \
    X(SteamAPI_ISteamMatchmaking_RequestLobbyList) X(SteamAPI_ISteamMatchmaking_AddRequestLobbyListStringFilter) \
    X(SteamAPI_ISteamMatchmaking_AddRequestLobbyListDistanceFilter) X(SteamAPI_ISteamMatchmaking_AddRequestLobbyListFilterSlotsAvailable) \
    X(SteamAPI_ISteamMatchmaking_GetLobbyByIndex) X(SteamAPI_ISteamMatchmaking_CreateLobby) X(SteamAPI_ISteamMatchmaking_JoinLobby) \
    X(SteamAPI_ISteamMatchmaking_LeaveLobby) X(SteamAPI_ISteamMatchmaking_GetNumLobbyMembers) X(SteamAPI_ISteamMatchmaking_GetLobbyMemberByIndex) \
    X(SteamAPI_ISteamMatchmaking_SetLobbyData) \
    X(SteamAPI_ISteamNetworkingMessages_SendMessageToUser) X(SteamAPI_ISteamNetworkingMessages_ReceiveMessagesOnChannel) \
    X(SteamAPI_ISteamNetworkingMessages_AcceptSessionWithUser) X(SteamAPI_ISteamNetworkingMessages_CloseSessionWithUser) \
    X(SteamAPI_ISteamNetworkingUtils_InitRelayNetworkAccess) \
    X(SteamAPI_SteamNetworkingIdentity_Clear) X(SteamAPI_SteamNetworkingIdentity_SetSteamID64) X(SteamAPI_SteamNetworkingIdentity_GetSteamID64) \
    X(SteamAPI_SteamNetworkingMessage_t_Release)
#define X(name) decltype(&::name) p_##name = nullptr;
UN3_STEAM(X)
#undef X

constexpr int kChannel = 33;
const char kRoomKey[] = "un3room";
using Clock = std::chrono::steady_clock;

ISteamUser *g_user = nullptr;
ISteamUtils *g_utils = nullptr;
ISteamMatchmaking *g_rooms = nullptr;
ISteamNetworkingMessages *g_messages = nullptr;
SteamNetworkingIdentity g_peer;
std::uint64_t g_me = 0, g_other = 0, g_lobby = 0;
bool g_open = false;

bool start(std::string &why) {
    // Valve's test game: there is no Steam page for this one. No overlay, it would hook into the graphics.
    SetEnvironmentVariableA("SteamAppId", "480");
    SetEnvironmentVariableA("SteamGameId", "480");
    SetEnvironmentVariableA("SteamNoOverlayUI", "1");
    const HMODULE lib = LoadLibraryA("steam_api64.dll");
    if (!lib) { why = "steam_api64.dll is missing next to the game program"; return false; }
#define X(name) p_##name = reinterpret_cast<decltype(p_##name)>(reinterpret_cast<void *>(GetProcAddress(lib, #name))); \
    if (!p_##name) { why = "steam_api64.dll is another version (" #name ")"; return false; }
    UN3_STEAM(X)
#undef X
    SteamErrMsg text{};
    ESteamAPIInitResult r = p_SteamAPI_InitFlat(&text);
    // Steam may only just have been opened
    for (int i = 0; i < 15 && r == k_ESteamAPIInitResult_NoSteamClient; ++i) {
        std::this_thread::sleep_for(std::chrono::seconds(1));
        r = p_SteamAPI_InitFlat(&text);
    }
    if (r == k_ESteamAPIInitResult_NoSteamClient) { why = "Steam is not open. Start Steam, sign in and try again"; return false; }
    if (r != k_ESteamAPIInitResult_OK) { why = std::string("Steam did not start: ") + text; return false; }
    g_open = true;
    g_user = p_SteamAPI_SteamUser_v023();
    g_utils = p_SteamAPI_SteamUtils_v011();
    g_rooms = p_SteamAPI_SteamMatchmaking_v009();
    g_messages = p_SteamAPI_SteamNetworkingMessages_SteamAPI_v002();
    ISteamNetworkingUtils *net = p_SteamAPI_SteamNetworkingUtils_SteamAPI_v004();
    if (!g_user || !g_utils || !g_rooms || !g_messages || !net) { why = "Steam does not offer online rooms right now"; return false; }
    if (!p_SteamAPI_ISteamUser_BLoggedOn(g_user)) { why = "Steam is offline. Go online in Steam and try again"; return false; }
    g_me = p_SteamAPI_ISteamUser_GetSteamID(g_user);
    p_SteamAPI_ISteamNetworkingUtils_InitRelayNetworkAccess(net);
    return true;
}

// Waits for the answer to a question to Steam.
template <typename T> bool answer(SteamAPICall_t call, T &out) {
    if (call == k_uAPICallInvalid) return false;
    const auto t = Clock::now();
    while (Clock::now() - t < std::chrono::seconds(15)) {
        p_SteamAPI_RunCallbacks();
        bool failed = false;
        if (p_SteamAPI_ISteamUtils_IsAPICallCompleted(g_utils, call, &failed))
            return !failed && p_SteamAPI_ISteamUtils_GetAPICallResult(g_utils, call, &out, sizeof out, T::k_iCallback, &failed) && !failed;
        std::this_thread::sleep_for(std::chrono::milliseconds(10));
    }
    return false;
}

// The oldest other room with this code (by number, so that two players who both opened one agree on which stays), or 0.
std::uint64_t find(const std::string &code) {
    p_SteamAPI_ISteamMatchmaking_AddRequestLobbyListStringFilter(g_rooms, kRoomKey, code.c_str(), k_ELobbyComparisonEqual);
    p_SteamAPI_ISteamMatchmaking_AddRequestLobbyListDistanceFilter(g_rooms, k_ELobbyDistanceFilterWorldwide);
    p_SteamAPI_ISteamMatchmaking_AddRequestLobbyListFilterSlotsAvailable(g_rooms, 1);
    LobbyMatchList_t list{};
    if (!answer(p_SteamAPI_ISteamMatchmaking_RequestLobbyList(g_rooms), list)) return 0;
    std::uint64_t best = 0;
    for (std::uint32_t i = 0; i < list.m_nLobbiesMatching; ++i) {
        const std::uint64_t id = p_SteamAPI_ISteamMatchmaking_GetLobbyByIndex(g_rooms, static_cast<int>(i));
        if (id && id != g_lobby && (!best || id < best)) best = id;
    }
    return best;
}

std::uint64_t someone_else() {
    const int n = p_SteamAPI_ISteamMatchmaking_GetNumLobbyMembers(g_rooms, g_lobby);
    for (int i = 0; i < n; ++i) {
        const std::uint64_t id = p_SteamAPI_ISteamMatchmaking_GetLobbyMemberByIndex(g_rooms, g_lobby, i);
        if (id && id != g_me) return id;
    }
    return 0;
}

// What the room is listed under: other programs can see it, so not the code itself.
std::string listed(const std::string &room) {
    std::uint64_t h = 0xCBF29CE484222325ull;
    for (int round = 0; round < 1000; ++round)
        for (const char c : room) h = (h ^ static_cast<unsigned char>(c)) * 0x100000001B3ull;
    char text[32];
    std::snprintf(text, sizeof text, "%016llx", static_cast<unsigned long long>(h));
    return text;
}

}

void leave_room() {
    if (g_open && g_lobby) p_SteamAPI_ISteamMatchmaking_LeaveLobby(g_rooms, g_lobby);
    g_lobby = 0;
}

bool pair(const std::string &room, int &player, std::uint32_t &session, std::string &why) {
    std::fprintf(stderr, "[online] asking Steam for room %s\n", room.c_str());
    if (!start(why)) { close(); return false; }
    const std::string code = listed(room);
    bool told = false;
    auto joined = Clock::now();
    auto searched = Clock::now() - std::chrono::hours(1);
    while (!g_other) {
        p_SteamAPI_RunCallbacks();
        if (g_lobby) g_other = someone_else();
        if (g_other) break;
        // alone in a room somebody else opened: they have gone, start over. Steam may name them a moment late, though.
        if (g_lobby && player == 1 && Clock::now() - joined > std::chrono::seconds(5)) leave_room();
        if (Clock::now() - searched > std::chrono::seconds(3)) {
            searched = Clock::now();
            const std::uint64_t there = find(code);
            if (g_lobby && (g_other = someone_else())) break;      // came in meanwhile
            if (there && (!g_lobby || there < g_lobby)) {
                leave_room();
                LobbyEnter_t in{};
                if (answer(p_SteamAPI_ISteamMatchmaking_JoinLobby(g_rooms, there), in) && in.m_EChatRoomEnterResponse == k_EChatRoomEnterResponseSuccess) {
                    g_lobby = there;
                    player = 1;
                    joined = Clock::now();
                    std::fprintf(stderr, "[online] found the room\n");
                }
            } else if (!g_lobby) {
                LobbyCreated_t made{};
                if (!answer(p_SteamAPI_ISteamMatchmaking_CreateLobby(g_rooms, k_ELobbyTypeInvisible, 2), made) || made.m_eResult != k_EResultOK) {
                    why = "Steam could not open a room";
                    close();
                    return false;
                }
                g_lobby = made.m_ulSteamIDLobby;
                p_SteamAPI_ISteamMatchmaking_SetLobbyData(g_rooms, g_lobby, kRoomKey, code.c_str());
                player = 0;
                if (!told) { told = true; std::fprintf(stderr, "[online] waiting for the other player\n"); }
            }
        }
        std::this_thread::sleep_for(std::chrono::milliseconds(50));
    }
    session = static_cast<std::uint32_t>(g_lobby ^ (g_lobby >> 32)) | 1u;
    p_SteamAPI_SteamNetworkingIdentity_Clear(&g_peer);
    p_SteamAPI_SteamNetworkingIdentity_SetSteamID64(&g_peer, g_other);
    return true;
}

void send(const void *data, std::size_t size) {
    // unreliable and at once: GekkoNet repeats what matters, and a late packet is worth nothing
    p_SteamAPI_ISteamNetworkingMessages_SendMessageToUser(g_messages, g_peer, data, static_cast<uint32>(size),
        k_nSteamNetworkingSend_UnreliableNoNagle | k_nSteamNetworkingSend_AutoRestartBrokenSession, kChannel);
}

bool receive(std::vector<std::uint8_t> &data) {
    static auto pumped = Clock::now();
    if (Clock::now() - pumped > std::chrono::milliseconds(20)) {
        pumped = Clock::now();
        p_SteamAPI_RunCallbacks();
        p_SteamAPI_ISteamNetworkingMessages_AcceptSessionWithUser(g_messages, g_peer);   // only ever from the one in our room
    }
    SteamNetworkingMessage_t *m = nullptr;
    while (p_SteamAPI_ISteamNetworkingMessages_ReceiveMessagesOnChannel(g_messages, kChannel, &m, 1) == 1 && m) {
        const bool ours = p_SteamAPI_SteamNetworkingIdentity_GetSteamID64(&m->m_identityPeer) == g_other;
        if (ours) data.assign(static_cast<const std::uint8_t *>(m->m_pData), static_cast<const std::uint8_t *>(m->m_pData) + m->m_cbSize);
        p_SteamAPI_SteamNetworkingMessage_t_Release(m);
        m = nullptr;
        if (ours) return true;
    }
    return false;
}

void close() {
    if (!g_open) return;
    leave_room();
    if (g_other) {
        std::this_thread::sleep_for(std::chrono::milliseconds(200));   // let the goodbye out
        p_SteamAPI_ISteamNetworkingMessages_CloseSessionWithUser(g_messages, g_peer);
    }
    g_open = false;
    p_SteamAPI_Shutdown();
}

}

#else

namespace ps2::rollback::steam {
bool pair(const std::string &, int &, std::uint32_t &, std::string &why) { why = "this program was built without Steam"; return false; }
void send(const void *, std::size_t) {}
bool receive(std::vector<std::uint8_t> &) { return false; }
void leave_room() {}
void close() {}
}

#endif
