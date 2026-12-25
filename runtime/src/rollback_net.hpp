#pragma once
// The connection between two players: over UDP, straight to each other or through the server (server/un3_server.cpp).
#include "ps2/rollback.hpp"

#include <string>
#include <vector>

namespace ps2::rollback::net {

struct Start { int player = 0; std::uint32_t time = 0; int delay = 2; };

// spec: "server=host:port;room=CODE;name=NAME", "steam=1;room=CODE", "host=PORT" or "join=ADDRESS:PORT". Blocks until both are ready; card: player 1's
// memory card goes to player 2. False with a reason when it cannot be done.
bool connect(const std::string &spec, std::uint64_t version, std::vector<std::uint8_t> &card, int delay, Start &start, std::string &why);

// GekkoNet's packets, as they are
void send(const void *data, std::size_t size);
bool receive(std::vector<std::uint8_t> &data, bool &bye);   // one, does not wait; bye: the other one has left
void bye();
double silence_ms();                    // since the other one was last heard
const char *route();

}
