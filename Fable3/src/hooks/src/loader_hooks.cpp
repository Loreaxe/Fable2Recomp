// refii - Fable 3's side of the loader in which Godot holds the files (core/loader_guest.h).
//
// Addresses are the Fable 3 TU3 IDB; the disc's are in the config rows. sub_83165AF0, the open by hash
// (loader_check_hooks.cpp states its hash), finds the file in the root file system, where a mod's file has
// already taken the game's place (vfs_hooks.cpp), and hands it to sub_83165970(file, offset, size, out, ..),
// which makes the request. The memory file is the game's CMemoryFile, made by its own sub_82DBFE90; its
// destructor sub_82DBFC58 tells when the game has let go of the bytes. GetSize is slot 7 of a file.
// The limit is the game's own: 10 MB read and not taken over.

#include "core/loader_guest.h"

REX_EXTERN(__imp__rex_ResourceManager_OpenInternal);
REX_EXTERN(__imp__rex_VfsMemoryFile_Create);
REX_EXTERN(__imp__rex_VfsMemoryFile_Dtor);

namespace {
constexpr refii::loader::Game kGame{&__imp__rex_ResourceManager_OpenInternal, &__imp__rex_VfsMemoryFile_Create,
                                    7u, 10u * 1024u * 1024u};
}  // namespace

REX_EXTERN(rex_ResourceManager_OpenInternal) { refii::loader::OpenFile(ctx, base, kGame); }

REX_EXTERN(rex_VfsMemoryFile_Dtor) {
  refii::loader::MemoryFileEnds(ctx.r3.u32);
  __imp__rex_VfsMemoryFile_Dtor(ctx, base);
}
