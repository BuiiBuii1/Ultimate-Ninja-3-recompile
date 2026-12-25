#pragma once
// Not Valve's file: the few calls into steam_api64.dll that online play needs, written down by hand from the public
// documentation (partner.steamgames.com/doc/api). Used when the Steamworks SDK is not in third_party/steamworks.
// Valve's licence allows passing on the DLL with a program, but not the SDK's own headers.
#include <cstdint>

struct ISteamUser;
struct ISteamUtils;
struct ISteamMatchmaking;
struct ISteamNetworkingMessages;
struct ISteamNetworkingUtils;

using uint32 = std::uint32_t;
using SteamAPICall_t = std::uint64_t;
using SteamErrMsg = char[1024];

enum ESteamAPIInitResult : int { k_ESteamAPIInitResult_OK = 0, k_ESteamAPIInitResult_NoSteamClient = 2 };
constexpr SteamAPICall_t k_uAPICallInvalid = 0;
constexpr int k_EResultOK = 1;
constexpr int k_ELobbyComparisonEqual = 0;
constexpr int k_ELobbyDistanceFilterWorldwide = 3;
constexpr int k_ELobbyTypeInvisible = 3;
constexpr std::uint32_t k_EChatRoomEnterResponseSuccess = 1;
constexpr int k_nSteamNetworkingSend_UnreliableNoNagle = 1;
constexpr int k_nSteamNetworkingSend_AutoRestartBrokenSession = 32;

struct LobbyEnter_t {
    static constexpr int k_iCallback = 504;
    std::uint64_t m_ulSteamIDLobby;
    std::uint32_t m_rgfChatPermissions;
    bool m_bLocked;
    std::uint32_t m_EChatRoomEnterResponse;
};
struct LobbyMatchList_t {
    static constexpr int k_iCallback = 510;
    std::uint32_t m_nLobbiesMatching;
};
struct LobbyCreated_t {
    static constexpr int k_iCallback = 513;
    int m_eResult;
    std::uint64_t m_ulSteamIDLobby;
};

#pragma pack(push, 1)
struct SteamNetworkingIdentity {
    int m_eType;
    int m_cbSize;
    unsigned char m_data[128];
};
#pragma pack(pop)

struct SteamNetworkingMessage_t {   // only the beginning; the library makes and frees these
    void *m_pData;
    int m_cbSize;
    std::uint32_t m_conn;
    SteamNetworkingIdentity m_identityPeer;
};

extern "C" {
ESteamAPIInitResult SteamAPI_InitFlat(SteamErrMsg *);
void SteamAPI_Shutdown();
void SteamAPI_RunCallbacks();
ISteamUser *SteamAPI_SteamUser_v023();
ISteamUtils *SteamAPI_SteamUtils_v011();
ISteamMatchmaking *SteamAPI_SteamMatchmaking_v009();
ISteamNetworkingMessages *SteamAPI_SteamNetworkingMessages_SteamAPI_v002();
ISteamNetworkingUtils *SteamAPI_SteamNetworkingUtils_SteamAPI_v004();
bool SteamAPI_ISteamUser_BLoggedOn(ISteamUser *);
std::uint64_t SteamAPI_ISteamUser_GetSteamID(ISteamUser *);
bool SteamAPI_ISteamUtils_IsAPICallCompleted(ISteamUtils *, SteamAPICall_t, bool *);
bool SteamAPI_ISteamUtils_GetAPICallResult(ISteamUtils *, SteamAPICall_t, void *, int, int, bool *);
SteamAPICall_t SteamAPI_ISteamMatchmaking_RequestLobbyList(ISteamMatchmaking *);
void SteamAPI_ISteamMatchmaking_AddRequestLobbyListStringFilter(ISteamMatchmaking *, const char *, const char *, int);
void SteamAPI_ISteamMatchmaking_AddRequestLobbyListDistanceFilter(ISteamMatchmaking *, int);
void SteamAPI_ISteamMatchmaking_AddRequestLobbyListFilterSlotsAvailable(ISteamMatchmaking *, int);
std::uint64_t SteamAPI_ISteamMatchmaking_GetLobbyByIndex(ISteamMatchmaking *, int);
SteamAPICall_t SteamAPI_ISteamMatchmaking_CreateLobby(ISteamMatchmaking *, int, int);
SteamAPICall_t SteamAPI_ISteamMatchmaking_JoinLobby(ISteamMatchmaking *, std::uint64_t);
void SteamAPI_ISteamMatchmaking_LeaveLobby(ISteamMatchmaking *, std::uint64_t);
int SteamAPI_ISteamMatchmaking_GetNumLobbyMembers(ISteamMatchmaking *, std::uint64_t);
std::uint64_t SteamAPI_ISteamMatchmaking_GetLobbyMemberByIndex(ISteamMatchmaking *, std::uint64_t, int);
bool SteamAPI_ISteamMatchmaking_SetLobbyData(ISteamMatchmaking *, std::uint64_t, const char *, const char *);
int SteamAPI_ISteamNetworkingMessages_SendMessageToUser(ISteamNetworkingMessages *, const SteamNetworkingIdentity &, const void *, std::uint32_t, int, int);
int SteamAPI_ISteamNetworkingMessages_ReceiveMessagesOnChannel(ISteamNetworkingMessages *, int, SteamNetworkingMessage_t **, int);
bool SteamAPI_ISteamNetworkingMessages_AcceptSessionWithUser(ISteamNetworkingMessages *, const SteamNetworkingIdentity &);
bool SteamAPI_ISteamNetworkingMessages_CloseSessionWithUser(ISteamNetworkingMessages *, const SteamNetworkingIdentity &);
void SteamAPI_ISteamNetworkingUtils_InitRelayNetworkAccess(ISteamNetworkingUtils *);
void SteamAPI_SteamNetworkingIdentity_Clear(SteamNetworkingIdentity *);
void SteamAPI_SteamNetworkingIdentity_SetSteamID64(SteamNetworkingIdentity *, std::uint64_t);
std::uint64_t SteamAPI_SteamNetworkingIdentity_GetSteamID64(SteamNetworkingIdentity *);
void SteamAPI_SteamNetworkingMessage_t_Release(SteamNetworkingMessage_t *);
}
