# Builds the ReXGlue SDK submodule and installs it as the package our build finds.
#
#   cmake -P cmake/refii_build_sdk.cmake                       this machine's own, Release
#   cmake -DFETCH_TAGS=ON -P cmake/refii_build_sdk.cmake       a shallow checkout (CI)
#   cmake -DANDROID_NDK=<ndk> -P cmake/refii_build_sdk.cmake   Android ARM64
#
# Every platform's build runs this first: the SDK is a package now, not a part of our own build. The
# package goes to out/sdk/<platform>, where cmake/refii_rexglue.cmake looks when no other is named.
# Running it again builds only what changed.
#
# Options, all optional, each given with -D BEFORE -P:
#   SDK           the SDK source tree              (rexglue-net/rexglue-sdk)
#   PREFIX        where the package goes           (out/sdk/<platform>)
#   BUILD_DIR     the SDK's own build tree         (out/build/rexglue-sdk-<platform>)
#   CONFIG        its configuration                (Release, which every configuration of ours links)
#   REXNET        ON or OFF, the netplay module    (ON; needs Rust)
#   TRACY         ON or OFF, the in-game profiler  (ON, OFF for Android)
#   C_COMPILER, CXX_COMPILER                       (clang-20 on Linux, clang elsewhere)
#   ANDROID_NDK, ANDROID_API                       (none; 31)
#   JOBS          compilers at once                (Ninja's own choice)
#   EXTRA         more configure arguments, a list
#   FETCH_TAGS    fetch the SDK's version tags when the checkout has none
#
# The SDK names its version after its v* tags, and our build asks for that version, so a checkout
# without them would build for an hour and then not be found. It is checked before anything is built.

cmake_minimum_required(VERSION 3.25)

get_filename_component(_root "${CMAKE_CURRENT_LIST_DIR}/.." ABSOLUTE)
include("${CMAKE_CURRENT_LIST_DIR}/refii_sdk_package.cmake")

if(NOT SDK)
    set(SDK "${_root}/rexglue-net/rexglue-sdk")
endif()
get_filename_component(SDK "${SDK}" ABSOLUTE)
if(NOT EXISTS "${SDK}/CMakeLists.txt")
    message(FATAL_ERROR "No ReXGlue SDK at ${SDK}. Run: git submodule update --init --recursive rexglue-net/rexglue-sdk")
endif()
if(NOT CONFIG)
    set(CONFIG Release)
endif()
if(NOT DEFINED REXNET)
    set(REXNET ON)
endif()
if(NOT DEFINED TRACY)
    # The dev menu's Tracy tab (F4) and the captures of a crash. Phones have never had it.
    if(ANDROID_NDK)
        set(TRACY OFF)
    else()
        set(TRACY ON)
    endif()
endif()
if(NOT ANDROID_API)
    set(ANDROID_API 31)
endif()

refii_sdk_platform(_platform "${ANDROID_NDK}")
if(NOT PREFIX)
    set(PREFIX "${_root}/out/sdk/${_platform}")
endif()
if(NOT BUILD_DIR)
    set(BUILD_DIR "${_root}/out/build/rexglue-sdk-${_platform}")
endif()
get_filename_component(PREFIX "${PREFIX}" ABSOLUTE)
get_filename_component(BUILD_DIR "${BUILD_DIR}" ABSOLUTE)

# --- The version ----------------------------------------------------------------------------------
find_package(Git REQUIRED)
macro(_refii_describe)
    execute_process(
        COMMAND "${GIT_EXECUTABLE}" -C "${SDK}" describe --tags --long --match "v[0-9]*"
        RESULT_VARIABLE _status OUTPUT_VARIABLE _described ERROR_QUIET OUTPUT_STRIP_TRAILING_WHITESPACE)
endmacro()
_refii_describe()
if(NOT _status EQUAL 0 AND FETCH_TAGS)
    execute_process(
        COMMAND "${GIT_EXECUTABLE}" -C "${SDK}" rev-parse --is-shallow-repository
        OUTPUT_VARIABLE _shallow OUTPUT_STRIP_TRAILING_WHITESPACE)
    set(_unshallow "")
    if(_shallow STREQUAL "true")
        set(_unshallow --unshallow)
    endif()
    message(STATUS "Fetching the SDK's version tags")
    execute_process(
        COMMAND "${GIT_EXECUTABLE}" -C "${SDK}" fetch --quiet --tags --no-recurse-submodules
                ${_unshallow} --filter=blob:none origin
        COMMAND_ERROR_IS_FATAL ANY)
    _refii_describe()
endif()
if(NOT _status EQUAL 0 OR NOT _described MATCHES "^v${REFII_REXGLUE_VERSION}-")
    message(FATAL_ERROR
        "The SDK at ${SDK} is not described by the tag v${REFII_REXGLUE_VERSION} (git says '${_described}'), so its "
        "package would not be the version this build asks for. Fetch the tags of the SDK's repository "
        "(git -C ${SDK} fetch --tags --unshallow, or -DFETCH_TAGS=ON), and see that they are pushed there.")
endif()
execute_process(
    COMMAND "${GIT_EXECUTABLE}" -C "${SDK}" rev-parse HEAD
    OUTPUT_VARIABLE _commit OUTPUT_STRIP_TRAILING_WHITESPACE COMMAND_ERROR_IS_FATAL ANY)

# --- Configure ------------------------------------------------------------------------------------
set(_arguments
    -S "${SDK}" -B "${BUILD_DIR}" -G Ninja
    "-DCMAKE_BUILD_TYPE=${CONFIG}"
    "-DCMAKE_INSTALL_PREFIX=${PREFIX}"
    # One name on every system; some distributions' default is lib64.
    -DCMAKE_INSTALL_LIBDIR=lib
    -DREXGLUE_BUILD_TESTS=OFF
    "-DREXGLUE_ENABLE_REXNET=${REXNET}"
    # The profiler records in the game itself and opens no network port. A player's build has it and
    # the counters too, and on Windows the game starts without the profiler's DLL.
    "-DREXGLUE_ENABLE_TRACY=${TRACY}"
    "-DREXGLUE_TRACY_INGAME=${TRACY}"
    "-DREXGLUE_CAPSTONE_DIR=${_root}/src/thirdparty/capstone"
    "-DREXGLUE_TRACY_OPTIONAL=${TRACY}"
    # The program is Godot's, not one the SDK links. Its .NET binds the C++ standard library to the C
    # allocator first, so the SDK's own operator new would free, or hand out, memory of the other kind.
    -DREXGLUE_REPLACE_OPERATOR_NEW=OFF
    -DREXGLUE_ENABLE_PERF_COUNTERS=ON
    -DREXGLUE_PROFILE_RELEASE=ON)
if(ANDROID_NDK)
    if(NOT EXISTS "${ANDROID_NDK}/build/cmake/android.toolchain.cmake")
        message(FATAL_ERROR "ANDROID_NDK has no build/cmake/android.toolchain.cmake: ${ANDROID_NDK}")
    endif()
    list(APPEND _arguments
        "-DCMAKE_TOOLCHAIN_FILE=${ANDROID_NDK}/build/cmake/android.toolchain.cmake"
        -DANDROID_ABI=arm64-v8a "-DANDROID_PLATFORM=android-${ANDROID_API}" -DANDROID_STL=c++_shared
        # Libraries for phones with 4 and with 16 KiB pages.
        -DANDROID_SUPPORT_FLEXIBLE_PAGE_SIZES=ON
        # The generator runs on the phone or comes from a desktop package. The SDK would build a second
        # one for this machine, and need its Clang 20 and development packages for it.
        -DREXGLUE_ANDROID_HOST_TOOL=OFF)
    if(REXNET)
        list(APPEND _arguments -DRust_CARGO_TARGET=aarch64-linux-android)
    endif()
else()
    if(NOT CXX_COMPILER)
        if(CMAKE_HOST_WIN32 OR CMAKE_HOST_APPLE)
            set(C_COMPILER clang)
            set(CXX_COMPILER clang++)
        else()
            set(C_COMPILER clang-20)
            set(CXX_COMPILER clang++-20)
        endif()
    endif()
    list(APPEND _arguments "-DCMAKE_C_COMPILER=${C_COMPILER}" "-DCMAKE_CXX_COMPILER=${CXX_COMPILER}")
    if(_platform MATCHES "^(linux|win)-amd64$")
        # The CPU floor of the shipped libraries, as in CMakePresets.json: no AVX2 or FMA3.
        list(APPEND _arguments -DCMAKE_C_FLAGS=-march=x86-64-v2 -DCMAKE_CXX_FLAGS=-march=x86-64-v2)
    endif()
    if(CMAKE_HOST_APPLE)
        # As the macos-arm64-* presets of CMakePresets.json.
        list(APPEND _arguments -DCMAKE_OSX_ARCHITECTURES=arm64 -DCMAKE_OSX_DEPLOYMENT_TARGET=13.3)
        # No Vulkan SDK is needed to build. The Vulkan driver of the SDK (Classic) starts on a Mac only
        # where the system has a Vulkan loader.
        list(APPEND _arguments -DREXGLUE_MACOS_VULKAN_RUNTIME=OFF)
    endif()
endif()
find_program(_ccache ccache)
if(_ccache AND NOT CMAKE_HOST_WIN32)
    list(APPEND _arguments "-DCMAKE_C_COMPILER_LAUNCHER=${_ccache}" "-DCMAKE_CXX_COMPILER_LAUNCHER=${_ccache}")
endif()
list(APPEND _arguments ${EXTRA})

message(STATUS "ReXGlue SDK ${_described} for ${_platform}: ${PREFIX}")
execute_process(COMMAND "${CMAKE_COMMAND}" ${_arguments} COMMAND_ERROR_IS_FATAL ANY)

# --- Build and install ----------------------------------------------------------------------------
set(_parallel "")
if(JOBS)
    set(_parallel --parallel ${JOBS})
endif()
execute_process(COMMAND "${CMAKE_COMMAND}" --build "${BUILD_DIR}" ${_parallel} COMMAND_ERROR_IS_FATAL ANY)

# A package holds one build. What an earlier one installed and this one does not would be found too.
# Only a folder this script filled is emptied.
if(EXISTS "${PREFIX}/${REFII_SDK_STAMP}")
    file(REMOVE_RECURSE "${PREFIX}")
endif()
execute_process(COMMAND "${CMAKE_COMMAND}" --install "${BUILD_DIR}" COMMAND_ERROR_IS_FATAL ANY)

# The SDK writes its libraries under its own source tree, by platform (REX_OUTPUT_DIR in its
# CMakeLists.txt). The code generator's are static and not installed, so our build takes them there:
# they are copied beside the package, which then stands on its own.
file(MAKE_DIRECTORY "${PREFIX}/${REFII_SDK_GENERATOR_FOLDER}")
foreach(_name IN LISTS REFII_SDK_GENERATOR_LIBRARIES)
    set(_found "")
    foreach(_file "lib${_name}.a" "${_name}.lib")
        if(EXISTS "${SDK}/out/${_platform}/${_file}")
            set(_found "${SDK}/out/${_platform}/${_file}")
        endif()
    endforeach()
    if(NOT _found)
        message(FATAL_ERROR "The SDK build left no ${_name} library in ${SDK}/out/${_platform}")
    endif()
    file(COPY "${_found}" DESTINATION "${PREFIX}/${REFII_SDK_GENERATOR_FOLDER}")
endforeach()
file(WRITE "${PREFIX}/${REFII_SDK_STAMP}" "${_commit}\n")
message(STATUS "ReXGlue SDK package ready: ${PREFIX}")
