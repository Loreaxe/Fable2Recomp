#pragma once

#include <string_view>

namespace refii::vfs {

/// What the setting `files_from_godot` says: "off", "models", "textures" or "all". The first call holds
/// until the program ends, and the environment's REFII_LOADER goes before it.
void SetLoaderKinds(std::string_view stated);

/// Godot's reader came, or is about to go: the loader (core/loader.h) may ask it from now on, with
/// nothing kept from the mount before, or starts no read any more (Loader::Stop).
void ResumeLoader();
void StopLoader();

}  // namespace refii::vfs
