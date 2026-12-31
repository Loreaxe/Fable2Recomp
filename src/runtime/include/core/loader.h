// refii - the loader in which Godot holds the game's files: a title's open by hash is answered with
// bytes Godot has read, in a memory file and a request of the game's own classes. Off unless the
// setting `files_from_godot` (refii.toml, refiii.toml) says "models", "textures" or "all", and off is the
// old way: the game's own queue reads its own banks. For test runs, by environment:
//
// REFII_LOADER          goes before the setting, with the same words
// REFII_LOADER_AT_ONCE  how large a file, in KB, may be read on the thread that opens it (512)
// REFII_LOADER_DELAY    a test: milliseconds every read of Godot's is made to take
//
// Never answered here, so always the game's own: names, writes, saves, databases, sound, video, a
// file a mod or an update puts in place (the title's override hooks serve those), a file of a download,
// and a file whose length in Godot's mount is not the length the game states for it.
//
// A C ABI, as the payload may import no C++ symbol (core/payload_bridge.h). The rules are in
// core/loader_core.h, the guest's side in core/loader_guest.h.

#pragma once

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

/// Whether the loader answers anything: no until the host has stated the setting, then the same for good.
int32_t refii_loader_on(void);

/// `size` bytes at `offset` of the resource `hash`, whose file is `whole` bytes long by the game's own
/// getter: the bytes, held until refii_loader_fill, or null when the game is to read them itself.
/// `held_limit`: null too while the game holds more than this many bytes it was given here.
void* refii_loader_take(uint32_t hash, uint32_t offset, uint32_t size, uint32_t whole, uint32_t held_limit);

/// Copies what refii_loader_take gave into `out` (null: nowhere) and lets go of it. 1 when copied.
int32_t refii_loader_fill(void* taken, uint8_t* out);

/// The guest's memory file `file` now holds `size` bytes given here; and a memory file, whoever's, ends.
void refii_loader_given(uint32_t file, uint32_t size);
void refii_loader_released(uint32_t file);

#ifdef __cplusplus
}
#endif
