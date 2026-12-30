set(REFII_ACHIEVEMENT_ROOT ${CMAKE_CURRENT_LIST_DIR})

# The guest-facing seam only: the kernel hooks write into it, the host bridge reads out of it.
# Definitions, the store, persistence and every pixel live in Godot (Engine_Achievements).
#
# ONE INSTANCE, IN refii_runtime. The seam is process state — the write ring, the unlocked set,
# the XDBF — and every library that reaches it must see the SAME state. As a STATIC library linked
# into two of them it existed twice, and which copy a call reached depended on load order. In 0.10
# the copy was the SDK's, whose kernel called the seam; 0.16's kernel is handed it as a store
# (src/host/host_achievements.h), and refii_runtime is the library that all our own share.
#
# OBJECT, not STATIC, because WINDOWS_EXPORT_ALL_SYMBOLS builds a library's .def from its own
# objects and never from inside a .lib. The bridge takes the header only and resolves the calls
# through refii_runtime.
add_library(refii_achievement OBJECT
    ${REFII_ACHIEVEMENT_ROOT}/src/achievement_runtime.cpp
    # The save a joining player's hero comes from, asked of the host (hero_save_choice.h).
    ${REFII_ACHIEVEMENT_ROOT}/src/hero_save_choice.cpp
)
set_target_properties(refii_achievement PROPERTIES
    POSITION_INDEPENDENT_CODE ON
)
target_include_directories(refii_achievement
    PUBLIC
        ${REFII_ACHIEVEMENT_ROOT}/include
)
