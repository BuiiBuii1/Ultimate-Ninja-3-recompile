#pragma once
// Two players find and reach each other through Steam (Steamworks SDK, third_party/steamworks): no server, no addresses shown.
#include <cstddef>
#include <cstdint>
#include <string>
#include <vector>

namespace ps2::rollback::steam {

// Waits in the room until somebody else is there. player: 0 for the one who opened it.
bool pair(const std::string &room, int &player, std::uint32_t &session, std::string &why);
void send(const void *data, std::size_t size);
bool receive(std::vector<std::uint8_t> &data);
void leave_room();   // once connected nobody else needs to find it
void close();

}
