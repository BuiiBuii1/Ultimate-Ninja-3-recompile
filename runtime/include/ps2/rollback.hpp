#pragma once
// Rollback for two players: the game runs on with a guess for the buttons that have not arrived yet; when they turn out different it
// goes back to the last step that was right and plays the steps since then again, unseen and unheard.
#include <cstddef>
#include <cstdint>
#include <ctime>
#include <string>

namespace ps2::rollback {

struct Input {
    std::uint16_t buttons = 0;
    std::uint8_t axes[4] = {0x80, 0x80, 0x80, 0x80};
    std::uint8_t l2 = 0, r2 = 0;
    bool operator==(const Input &) const = default;
};
static_assert(sizeof(Input) == 8);

// Online: finds the other player (see rollback_net.hpp for spec) and takes over player 1's memory card, as a copy that is never saved.
bool connect(const std::string &spec, const std::string &program, std::string &why);
bool online();
std::time_t clock(); // what the console's clock shows; the same for both players
void host_buttons(int pad, std::uint16_t pressed);  // this PC's controller, whichever player it is
void host_axis(int pad, int axis, std::uint8_t value);
void note_picture(const void *at, std::size_t size); // a picture read back from the graphics card: may differ a little between PCs

bool active();     // a session is running
bool replaying();  // steps are being played again: nothing may be shown, heard or written
bool drawing();    // false for replayed steps whose 3D picture nobody will see (textures still go through)
void init();       // reads the test settings (PS2_RB_TEST)
void apply_inputs(std::uint64_t frame); // at the start of a step
void step();       // from the main loop, right after a step has begun; may take the machine back
void report();

}
