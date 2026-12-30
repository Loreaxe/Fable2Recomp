# The ReXGlue 0.16 trial build (REFII_TRIAL_REXGLUE_016 in the top CMakeLists.txt).
#
#   cmake -G Ninja -B <build> -S . -DREFII_TRIAL_REXGLUE_016=ON -DCMAKE_BUILD_TYPE=Release
#         -DCMAKE_PREFIX_PATH=<installed SDK> -DREFII_REXGLUE_SDK_SOURCE_DIR=<its source tree>
#         -DREFII_REXGLUE_SDK_LIBRARY_DIR=<its out/<platform> folder, for the code generator>
#         -DREFII_GENERATED_DIR=<codegen output of REFII_GAME_VERSION>
#
# It takes the real library folders as they are. What it leaves out, and why:
#   src/binkdecode, src/xmadecode   an FFmpeg build of their own (cmake/refii_ffmpeg.cmake)
#   src/extractor, src/formats, src/shader, src/upscaler   name no ReXGlue at all
#   staging and packaging           Godot/build is for a build that is run

include(cmake/refii_rexglue.cmake)
set(REFII_GENERATED_DIR "" CACHE PATH "Codegen output of REFII_GAME_VERSION; empty leaves refii_generated out")
set(REFII_GAME_VERSION "Fable2TU1" CACHE STRING "The versions/<name> folder REFII_GENERATED_DIR came from")

option(REFII_TRIAL_SAVES "The title only starts with a marked copy of the saves (core/save_guard.h)" OFF)
if(REFII_TRIAL_SAVES)
    add_compile_definitions(REFII_TRIAL_SAVES=1)
endif()

refii_rexglue_use_sdk()
set(REFII_LIBRARY_OUTPUT_DIR "${CMAKE_BINARY_DIR}/lib")
set(REFII_RPATH_ORIGIN "\$ORIGIN")
set(REFII_STAGE_GODOT_BUILD OFF)
set(REFII_BUILD_TOOLS OFF)
set(REFII_CHECK_PAYLOAD_ABI ON)
if(NOT CMAKE_SYSTEM_PROCESSOR MATCHES "x86_64|AMD64|amd64")
    message(FATAL_ERROR "The trial build is x86-64 Linux only")
endif()
if(WIN32 OR APPLE OR ANDROID)
    message(FATAL_ERROR "The trial build is x86-64 Linux only")
endif()

function(refii_stage_windows_runtime_dlls target_name)
endfunction()
function(refii_stage_title_bridge target_name title)
endfunction()

# The shared state first, then each library that links it.
add_subdirectory(src/achievement)
add_subdirectory(src/runtime)
enable_language(C)
add_subdirectory(Fable2/src/lua)
add_subdirectory(src/payload)
add_subdirectory(Fable2/src/vfs)
add_subdirectory(Fable3/src/vfs)
add_subdirectory(Fable2/src/hooks)
add_subdirectory(Fable3/src/hooks)
add_subdirectory(src/host)
add_subdirectory(src/recompiler)
add_subdirectory(src/hostcore)
add_subdirectory(Fable2/src/hostbridge)
add_subdirectory(Fable3/src/hostbridge)

refii_define_stack_hook_check(refii_hooks refiii_hooks)
refii_define_guest_address_check(refii_hooks refiii_hooks)

foreach(_target refii_hooks refiii_hooks refii_payload_core)
    refii_payload_cpu_options(${_target})
endforeach()

if(REFII_GENERATED_DIR)
    if(REFII_GAME_VERSION MATCHES "^Fable3")
        # Its module is refiii_generated, with its own hooks and libraries, as the launcher builds it.
        set(REFII_HOOK_OBJECTS $<TARGET_OBJECTS:refiii_hooks>)
        set(REFII_LUA_LIBRARIES)
        set(REFII_VFS_LIBRARIES refiii_vfs)
        refii_add_generated_payload("${REFII_GENERATED_DIR}" refiii_generated Fable3)
    else()
        refii_add_generated_payload("${REFII_GENERATED_DIR}" refii_generated "")
    endif()
endif()

# Which executable the game code came from: guest_build_stamp.cpp states it at load.
if(REFII_GAME_VERSION STREQUAL "Fable2")
    target_compile_definitions(refii_hooks PRIVATE REFII_GUEST_BUILD_UNPATCHED=1)
elseif(REFII_GAME_VERSION STREQUAL "Fable3")
    target_compile_definitions(refiii_hooks PRIVATE REFII_GUEST_BUILD_UNPATCHED=1)
endif()
