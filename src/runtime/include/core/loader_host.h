#pragma once

namespace refii::vfs {

/// Godot's reader came, or is about to go: the loader (core/loader.h) may ask it from now on, with
/// nothing kept from the mount before, or asks nothing new once this returns (Loader::Stop).
void ResumeLoader();
void StopLoader();

}  // namespace refii::vfs
