#pragma once

namespace refii::vfs {

/// Godot's reader came, or is about to go: the loader check (core/loader_check.h) may ask it from now
/// on, or has asked it for the last time when this returns.
void ResumeLoaderCheck();
void StopLoaderCheck();

}  // namespace refii::vfs
