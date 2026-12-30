# ReXGlue, from an INSTALLED package of our own SDK branch (rexglue-net/rexglue-sdk).
#
#   cmake -P cmake/refii_build_sdk.cmake     builds the submodule and installs it to out/sdk/<platform>
#   cmake --preset <ours>                    finds it there
#
# Another package: -DREFII_REXGLUE_PACKAGE_DIR=<one that script made>, or -DCMAKE_PREFIX_PATH=<any
# install> -DREFII_REXGLUE_SDK_LIBRARY_DIR=<that SDK build's library folder, for the code generator>.
#
# Nothing of ours is laid over the SDK: what it needs is a commit on that branch, and what is Fable's
# is in src/. Up to 0.10 the files of rexglue-net/shadow were copied over the SDK's here.
include_guard(GLOBAL)

include(${CMAKE_CURRENT_LIST_DIR}/refii_sdk_package.cmake)

# The SDK's source tree, for what the package leaves out: FFmpeg, a few private headers, Tracy.
set(REFII_REXGLUE_SDK_SOURCE_DIR "${CMAKE_SOURCE_DIR}/rexglue-net/rexglue-sdk"
    CACHE PATH "The ReXGlue SDK source tree the installed package was built from")
set(REFII_REXGLUE_SDK_LIBRARY_DIR ""
    CACHE PATH "The SDK build's folder with the static libraries of the code generator")

# The package cmake/refii_build_sdk.cmake made. Named by its own folder, so that no other install a
# search would come to (the SDK enters each in CMake's user registry) can be taken for it.
if(ANDROID)
    refii_sdk_platform(_refii_sdk_platform ndk)
else()
    refii_sdk_platform(_refii_sdk_platform "")
endif()
set(REFII_REXGLUE_PACKAGE_DIR "${CMAKE_SOURCE_DIR}/out/sdk/${_refii_sdk_platform}"
    CACHE PATH "The ReXGlue SDK package cmake/refii_build_sdk.cmake installed")
unset(_refii_sdk_platform)
if(NOT REFII_REXGLUE_SDK_LIBRARY_DIR AND EXISTS "${REFII_REXGLUE_PACKAGE_DIR}/${REFII_SDK_STAMP}")
    set(rexglue_DIR "${REFII_REXGLUE_PACKAGE_DIR}/lib/cmake/rexglue" CACHE PATH "The ReXGlue SDK package" FORCE)
    set(REFII_REXGLUE_SDK_LIBRARY_DIR "${REFII_REXGLUE_PACKAGE_DIR}/${REFII_SDK_GENERATOR_FOLDER}")
endif()

# A build folder from before the installed package keeps the path of its own overlaid copy.
if(DEFINED REXSDK_DIR AND REXSDK_DIR MATCHES "/(rexglue-sdk-shadow|refii-rexglue-sdk|rexglue-sdk-patched)$")
    message(STATUS "Ignoring the overlaid ReXGlue copy of an earlier build: ${REXSDK_DIR}")
endif()
foreach(_refii_old IN ITEMS REXSDK_DIR REFII_REXGLUE_SHADOW_DIR REFII_REXGLUE_SHADOW_BUILD_DIR
                            REFII_REXGLUE_OUTPUT_ROOT REFII_REXGLUE_SELECTED_TREE)
    unset(${_refii_old} CACHE)
    unset(${_refii_old})
endforeach()
unset(_refii_old)

if(WIN32 AND CMAKE_CXX_COMPILER_VERSION VERSION_LESS "22.0")
    message(WARNING "ReXGlue ${REFII_REXGLUE_VERSION} needs Clang 22+ on Windows; found ${CMAKE_CXX_COMPILER_VERSION}")
elseif(NOT WIN32 AND NOT APPLE AND CMAKE_CXX_COMPILER_VERSION VERSION_LESS "20.0")
    message(WARNING
        "ReXGlue ${REFII_REXGLUE_VERSION} needs Clang 20+ on Linux (std::expected); found "
        "${CMAKE_CXX_COMPILER_VERSION}. Pass "
        "-DCMAKE_C_COMPILER=clang-20 -DCMAKE_CXX_COMPILER=clang++-20.")
endif()

option(REFII_REXGLUE_GENERATE_SOURCES_AT_CONFIGURE
    "Generate missing ReXGlue sources during configure" ON)
set(REFII_REXGLUE_CODEGEN_EXECUTABLE "" CACHE FILEPATH
    "Existing rexglue executable used for configure-time codegen; empty takes the package's")

# The SDK's modules our libraries link and the game carries. rexapu, rexhid and rexui are linked for
# the types and settings they own; our app replaces the first two at run time (src/host/refii_app.h).
set(REFII_REXGLUE_LINKED_MODULES filesystem apu hid ui)
set(REFII_REXGLUE_STAGED_MODULES
    base ppc kernel xam xbdm app filesystem apu hid ui gpu
    # Loaded by name at run time: the guest's own drawing (Classic).
    gpu-xenos-vulkan gpu-xenos-d3d12
    # The in-game profiler, in a package that was built with it.
    TracyClient)

# Finds the package and defines rex::runtime, the one name our folders link, and rex::codegen.
# A macro: find_package sets variables the caller reads.
macro(refii_rexglue_use_sdk)
    find_package(rexglue ${REFII_REXGLUE_VERSION} CONFIG)
    if(NOT rexglue_FOUND)
        message(FATAL_ERROR "No ReXGlue SDK ${REFII_REXGLUE_VERSION} package. Build it first:\n"
                            "  cmake -P cmake/refii_build_sdk.cmake\n"
                            "It goes to ${REFII_REXGLUE_PACKAGE_DIR}.")
    endif()
    if(NOT EXISTS "${REFII_REXGLUE_SDK_SOURCE_DIR}/src/codegen")
        message(FATAL_ERROR "REFII_REXGLUE_SDK_SOURCE_DIR is not the SDK's source tree: "
                            "'${REFII_REXGLUE_SDK_SOURCE_DIR}'")
    endif()

    if(NOT TARGET refii_rex_runtime)
        add_library(refii_rex_runtime INTERFACE)
        target_link_libraries(refii_rex_runtime INTERFACE rex::sdk)
        foreach(_refii_module IN LISTS REFII_REXGLUE_LINKED_MODULES)
            if(NOT TARGET rex::${_refii_module})
                message(FATAL_ERROR "The installed SDK has no rex::${_refii_module}")
            endif()
            target_link_libraries(refii_rex_runtime INTERFACE rex::${_refii_module})
        endforeach()
        unset(_refii_module)
        add_library(rex::runtime ALIAS refii_rex_runtime)
    endif()

    # The code generator: static libraries the SDK builds and does not install.
    if(NOT TARGET rex::codegen)
        set(_refii_lib "${CMAKE_STATIC_LIBRARY_PREFIX}")
        set(_refii_ext "${CMAKE_STATIC_LIBRARY_SUFFIX}")
        foreach(_refii_name IN LISTS REFII_SDK_GENERATOR_LIBRARIES)
            if(NOT EXISTS "${REFII_REXGLUE_SDK_LIBRARY_DIR}/${_refii_lib}${_refii_name}${_refii_ext}")
                message(FATAL_ERROR "REFII_REXGLUE_SDK_LIBRARY_DIR has no "
                                    "${_refii_lib}${_refii_name}${_refii_ext}: '${REFII_REXGLUE_SDK_LIBRARY_DIR}'")
            endif()
        endforeach()
        add_library(rex::codegen STATIC IMPORTED GLOBAL)
        set_target_properties(rex::codegen PROPERTIES
            IMPORTED_LOCATION "${REFII_REXGLUE_SDK_LIBRARY_DIR}/${_refii_lib}rexcodegen${_refii_ext}"
            # Its headers name toml++ types.
            INTERFACE_INCLUDE_DIRECTORIES "${REFII_REXGLUE_SDK_SOURCE_DIR}/thirdparty/tomlplusplus/include"
            INTERFACE_LINK_LIBRARIES
                "${REFII_REXGLUE_SDK_LIBRARY_DIR}/${_refii_lib}ppc_decoder${_refii_ext};${REFII_REXGLUE_SDK_LIBRARY_DIR}/${_refii_lib}xxhash${_refii_ext};rex::kernel;rex::app;rex::xam;rex::filesystem;rex::ui;rex::hid;rex::apu;rex::gpu")
        unset(_refii_lib)
        unset(_refii_ext)
        unset(_refii_name)
    endif()
endmacro()

# The files of the SDK the game carries, as generator expressions, for staging.
function(refii_rexglue_runtime_files out_var)
    set(_files "")
    foreach(_module IN LISTS REFII_REXGLUE_STAGED_MODULES)
        if(TARGET rex::${_module})
            list(APPEND _files "$<TARGET_FILE:rex::${_module}>")
        endif()
    endforeach()
    set(${out_var} "${_files}" PARENT_SCOPE)
endfunction()

# Runs the code generator during configure when generated/ holds no sources yet (a DEV build of the
# payload; a player's is the launcher's). The package brings the generator, so nothing is built first.
function(refii_rexglue_generate_sources_if_missing)
    if(EXISTS "${CMAKE_SOURCE_DIR}/generated/sources.cmake" OR NOT REFII_REXGLUE_GENERATE_SOURCES_AT_CONFIGURE)
        return()
    endif()
    set(_tool "${REFII_REXGLUE_CODEGEN_EXECUTABLE}")
    if(NOT _tool AND TARGET rex::rexglue)
        get_target_property(_tool rex::rexglue IMPORTED_LOCATION_RELEASE)
        if(NOT _tool)
            get_target_property(_tool rex::rexglue IMPORTED_LOCATION)
        endif()
    endif()
    if(NOT _tool)
        message(FATAL_ERROR "generated/sources.cmake is missing, and there is no rexglue to make it")
    endif()

    message(STATUS "Generating the missing game sources with ${_tool}")
    execute_process(
        COMMAND "${_tool}" codegen "${REFII_REXGLUE_MANIFEST}"
        WORKING_DIRECTORY "${CMAKE_SOURCE_DIR}"
        RESULT_VARIABLE _result)
    if(NOT _result EQUAL 0 OR NOT EXISTS "${CMAKE_SOURCE_DIR}/generated/sources.cmake")
        message(FATAL_ERROR "ReXGlue codegen failed (${_result})")
    endif()
endfunction()

# The game code in `generated_dir` as `module`, with our hooks and the payload's own sources: what the
# launcher builds on a player's machine. `folder` is the title's folder under the library folder, or "".
function(refii_add_generated_payload generated_dir module folder)
    if(NOT EXISTS "${generated_dir}/sources.cmake")
        message(FATAL_ERROR "No sources.cmake in ${generated_dir}")
    endif()
    include("${generated_dir}/sources.cmake")
    if(NOT GENERATED_SOURCES)
        message(FATAL_ERROR "${generated_dir}/sources.cmake names no GENERATED_SOURCES")
    endif()
    rexglue_cpu_flags(_cpu_flags)
    rexglue_recomp_options(_recomp_options _recomp_optimized)

    # The game code alone first, so the precompiled header and the recompiled code's options stay
    # off our own sources.
    add_library(refii_generated_code OBJECT ${GENERATED_SOURCES})
    set_target_properties(refii_generated_code PROPERTIES POSITION_INDEPENDENT_CODE ON)
    target_include_directories(refii_generated_code PUBLIC "${generated_dir}")
    target_link_libraries(refii_generated_code PUBLIC rex::runtime)
    target_compile_options(refii_generated_code PRIVATE ${_cpu_flags} ${_recomp_options})
    if(CMAKE_SYSTEM_PROCESSOR MATCHES "^(x86_64|amd64|AMD64)$" AND NOT MSVC)
        target_compile_options(refii_generated_code PRIVATE -mfma)
    endif()
    target_precompile_headers(refii_generated_code PRIVATE "${generated_dir}/refii_pch.h")

    add_library(${module} SHARED
        $<TARGET_OBJECTS:refii_generated_code>
        ${REFII_HOOK_OBJECTS}
        $<TARGET_OBJECTS:refii_payload_core>
        ${REFII_PAYLOAD_EXPORT_SOURCE})
    rexglue_apply_target_settings(${module})
    target_compile_definitions(${module} PRIVATE REFII_PAYLOAD_LOG_BRIDGE=1)
    target_include_directories(${module} PRIVATE "${generated_dir}")
    target_link_libraries(${module} PRIVATE
        rex::runtime refii_runtime ${REFII_LUA_LIBRARIES} ${REFII_VFS_LIBRARIES})
    # A name the module cannot resolve would otherwise end the process the first time it is called.
    # Apple's linker has no --no-undefined; its default is the same rule.
    if(NOT WIN32 AND NOT APPLE)
        target_link_options(${module} PRIVATE -Wl,--no-undefined)
    endif()
    set_target_properties(${module} PROPERTIES
        OUTPUT_NAME ${module}
        ARCHIVE_OUTPUT_DIRECTORY "${REFII_LIBRARY_OUTPUT_DIR}/${folder}"
        LIBRARY_OUTPUT_DIRECTORY "${REFII_LIBRARY_OUTPUT_DIR}/${folder}"
        RUNTIME_OUTPUT_DIRECTORY "${REFII_LIBRARY_OUTPUT_DIR}/${folder}")
endfunction()

# The compile options of a target that goes into the payload. No -mcmodel=large: 0.16 stops a guest
# thread by throwing out of recompiled code, and the unwind tables of the large model do not survive
# that. The SDK's own medium model covers the module.
#
# -mfma: the recompiler lowers every PPC fmadd/fmsub to std::fma, and without the instruction that is
# a library call. Payload targets only: they are built on the machine that runs them, never shipped.
function(refii_payload_cpu_options target_name)
    rexglue_cpu_flags(_cpu_flags)
    target_compile_options(${target_name} PRIVATE ${_cpu_flags})
    if(CMAKE_SYSTEM_PROCESSOR MATCHES "^(x86_64|amd64|AMD64)$" AND NOT MSVC)
        target_compile_options(${target_name} PRIVATE -mfma)
    endif()
    if(NOT MSVC AND NOT WIN32)
        target_compile_options(${target_name} PRIVATE -fasynchronous-unwind-tables)
    endif()
endfunction()

# The guest address check, before a hook is compiled: `base + address` compiles on every host and reads
# the wrong bytes from 0xE0000000 up where the SDK adds the physical offset in code (ARM64).
function(refii_define_guest_address_check)
    find_package(Python3 3.11 REQUIRED COMPONENTS Interpreter)
    set(REFII_GUEST_ADDRESS_CHECK "${CMAKE_SOURCE_DIR}/tools/check_guest_addresses.py" CACHE FILEPATH
        "tools/check_guest_addresses.py")
    if(NOT EXISTS "${REFII_GUEST_ADDRESS_CHECK}")
        message(FATAL_ERROR "No guest address check at ${REFII_GUEST_ADDRESS_CHECK}")
    endif()
    set(_refii_address_inputs "")
    foreach(_tree src Fable2/src Fable3/src)
        foreach(_extension cpp h inl)
            file(GLOB_RECURSE _refii_found CONFIGURE_DEPENDS "${CMAKE_SOURCE_DIR}/${_tree}/*.${_extension}")
            list(APPEND _refii_address_inputs ${_refii_found})
        endforeach()
    endforeach()
    list(FILTER _refii_address_inputs EXCLUDE REGEX "/thirdparty/|/assetbrowser-sdk/")
    set(_refii_address_stamp "${CMAKE_BINARY_DIR}/guest_addresses_checked")
    add_custom_command(
        OUTPUT "${_refii_address_stamp}"
        COMMAND Python3::Interpreter "${REFII_GUEST_ADDRESS_CHECK}" "${CMAKE_SOURCE_DIR}"
        COMMAND ${CMAKE_COMMAND} -E touch "${_refii_address_stamp}"
        DEPENDS "${REFII_GUEST_ADDRESS_CHECK}" ${_refii_address_inputs}
        COMMENT "Checking that every guest address is translated through GuestAt or GuestPtr"
        VERBATIM)
    add_custom_target(refii_guest_address_check ALL DEPENDS "${_refii_address_stamp}")
    foreach(_target IN LISTS ARGN)
        if(TARGET ${_target})
            add_dependencies(${_target} refii_guest_address_check)
        endif()
    endforeach()
endfunction()

# The stack hook check, before a hook is compiled: a mid function hook that reads ctx.r1 itself
# compiles, links and reads the wrong stack slot (0.16 lowers r1 around the call).
function(refii_define_stack_hook_check)
    find_package(Python3 3.11 REQUIRED COMPONENTS Interpreter)
    set(REFII_STACK_HOOK_CHECK "${CMAKE_SOURCE_DIR}/tools/check_stack_hooks.py" CACHE FILEPATH
        "tools/check_stack_hooks.py")
    if(NOT EXISTS "${REFII_STACK_HOOK_CHECK}")
        message(FATAL_ERROR "No stack hook check at ${REFII_STACK_HOOK_CHECK}")
    endif()
    file(GLOB_RECURSE _refii_hook_inputs CONFIGURE_DEPENDS
        "${CMAKE_SOURCE_DIR}/Fable*/versions/*_config.toml" "${CMAKE_SOURCE_DIR}/Fable*/src/*.cpp")
    set(_refii_stack_stamp "${CMAKE_BINARY_DIR}/stack_hooks_checked")
    add_custom_command(
        OUTPUT "${_refii_stack_stamp}"
        COMMAND Python3::Interpreter "${REFII_STACK_HOOK_CHECK}" "${CMAKE_SOURCE_DIR}"
        COMMAND ${CMAKE_COMMAND} -E touch "${_refii_stack_stamp}"
        DEPENDS "${REFII_STACK_HOOK_CHECK}" ${_refii_hook_inputs}
        COMMENT "Checking that every mid function hook reads the guest stack through HookedFrame"
        VERBATIM)
    add_custom_target(refii_stack_hook_check ALL DEPENDS "${_refii_stack_stamp}")
    foreach(_target IN LISTS ARGN)
        if(TARGET ${_target})
            add_dependencies(${_target} refii_stack_hook_check)
        endif()
    endforeach()
endfunction()
