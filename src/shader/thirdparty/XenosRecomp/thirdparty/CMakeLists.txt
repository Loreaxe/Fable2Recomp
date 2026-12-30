# Everything here goes into the translator itself. xxHash leaves BUILD_SHARED_LIBS=ON in the cache, and
# the next configure of the same folder would make fmt a library of its own, which no package holds.
set(BUILD_SHARED_LIBS OFF)
# The translator is a shared library, so what goes into it has to be position independent.
set(CMAKE_POSITION_INDEPENDENT_CODE ON)

if (NOT TARGET fmt::fmt)
    add_subdirectory("${XENOS_RECOMP_THIRDPARTY_ROOT}/fmt")
endif()

if (NOT TARGET xxHash::xxhash)
    add_subdirectory("${XENOS_RECOMP_THIRDPARTY_ROOT}/xxHash/cmake_unofficial")
endif()

if (NOT TARGET libzstd)
    add_subdirectory("${XENOS_RECOMP_THIRDPARTY_ROOT}/zstd/build/cmake")
endif()

if (NOT TARGET Microsoft::DirectXShaderCompiler)
    add_subdirectory("${XENOS_RECOMP_THIRDPARTY_ROOT}/dxc-bin")
endif()
