# The names cmake/refii_build_sdk.cmake (which makes the SDK package) and cmake/refii_rexglue.cmake
# (which finds it) share.
include_guard(GLOBAL)

# Exact to the patch level: the generated code and the runtime are one version or nothing.
set(REFII_REXGLUE_VERSION 0.16.1)

# The static libraries of the code generator, which the SDK builds and does not install, and the
# folder of the package they are kept in.
set(REFII_SDK_GENERATOR_LIBRARIES rexcodegen ppc_decoder xxhash)
set(REFII_SDK_GENERATOR_FOLDER refii-generator)
# The SDK commit a package was built from.
set(REFII_SDK_STAMP refii-sdk-commit.txt)

# The SDK's own name for the platform it is built for (REX_PLATFORM): this machine's, or Android's
# when `ndk` is not empty. A script has no CMAKE_SYSTEM_PROCESSOR, so the machine is asked.
function(refii_sdk_platform out_var ndk)
    if(ndk)
        set(${out_var} android-arm64 PARENT_SCOPE)
        return()
    endif()
    cmake_host_system_information(RESULT _machine QUERY OS_PLATFORM)
    if(_machine MATCHES "^(aarch64|arm64|ARM64)$")
        set(_arch arm64)
    else()
        set(_arch amd64)
    endif()
    if(CMAKE_HOST_WIN32)
        set(_system win)
    elseif(CMAKE_HOST_APPLE)
        set(_system mac)
    else()
        set(_system linux)
    endif()
    set(${out_var} "${_system}-${_arch}" PARENT_SCOPE)
endfunction()
