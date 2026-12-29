# Fable 3's host bridge — the C ABI Godot P/Invokes to host Fable 3's guest.
#
# The shared core (refii_hostcore, src/hostcore) linked whole, plus Fable 3's feeds: the world
# (level_feed.cpp); no part of its own in the core's lifecycle yet. The shell's title
# feeds it does not state are answered as nothing in unstated_feeds.cpp. Target refiii_hostbridge
# (refiii is Fable 3's key, as refii is Fable 2's), file librefii_hostbridge in its own output
# directory so it does not collide with Fable 2's, staged to bin/Fable3/.

add_library(refiii_hostbridge SHARED
    ${CMAKE_CURRENT_LIST_DIR}/src/host_bridge.cpp
    # The world the guest states: its level, level change, scenario, readiness, camera and the
    # build hold.
    ${CMAKE_CURRENT_LIST_DIR}/src/level_feed.cpp
    # The entities the guest holds: the walk, transforms, models, poses and heroes.
    ${CMAKE_CURRENT_LIST_DIR}/src/entity_feed.cpp
    # Each hero's dog as the game binds it (sub_82399CB8).
    ${CMAKE_CURRENT_LIST_DIR}/src/companion_feed.cpp
    # The world icons and emotion choices the guest states (Fable3/src/hooks/src/world_icon_hooks.cpp).
    ${CMAKE_CURRENT_LIST_DIR}/src/icon_feed.cpp
    # The aim reticules' records as their draw reads them (Fable3/src/hooks/src/reticle_hooks.cpp states the objects).
    ${CMAKE_CURRENT_LIST_DIR}/src/reticle_feed.cpp
    # The classic renderer's sources: frame constants, theme, lights, shadow spheres, mists,
    # weather, particles and trails.
    ${CMAKE_CURRENT_LIST_DIR}/src/classic_feed.cpp
    # The lighting the guest states: its environment theme stack, layer by layer at its weights.
    ${CMAKE_CURRENT_LIST_DIR}/src/lighting_feed.cpp
    # The clips each rig plays: the animation manager's records and their render trees.
    ${CMAKE_CURRENT_LIST_DIR}/src/anim_feed.cpp
    # The world the guest's entry points state (Fable3/src/hooks/src/world_hooks.cpp): the level's
    # standing, the live effects and their placement, the decals.
    ${CMAKE_CURRENT_LIST_DIR}/src/world_feed.cpp
    # Whether the guest poses each rig this tick (sub_82205E00), so the shell holds what it holds.
    ${CMAKE_CURRENT_LIST_DIR}/src/pose_gate_feed.cpp
    # The map table the guest presents (Fable3/src/hooks/src/map_table_hooks.cpp).
    ${CMAKE_CURRENT_LIST_DIR}/src/map_table_feed.cpp
)

# The whole core, --no-undefined and OUTPUT_NAME refii_hostbridge (src/hostcore/CMakeLists.txt).
refii_link_hostcore(refiii_hostbridge)

# Which build the payload stated, and the address table: refiii_vfs's, one copy in the process.
target_link_libraries(refiii_hostbridge PRIVATE refiii_vfs)

set_target_properties(refiii_hostbridge PROPERTIES
    ARCHIVE_OUTPUT_DIRECTORY "${REFII_LIBRARY_OUTPUT_DIR}/Fable3"
    LIBRARY_OUTPUT_DIRECTORY "${REFII_LIBRARY_OUTPUT_DIR}/Fable3"
    RUNTIME_OUTPUT_DIRECTORY "${REFII_LIBRARY_OUTPUT_DIR}/Fable3"
)

# Restaged after every link: the shared natives to bin/, Fable 3's instance
# (REFII_TITLE_INSTANCE_TARGETS_Fable3) to bin/Fable3/.
refii_stage_title_bridge(refiii_hostbridge Fable3)

# The entity walk's span reads (entity_walk.h) against the per-field reads on synthetic guest
# memory, run after every link of the test: a difference fails the build. Header-only, no guest.
if(NOT CMAKE_CROSSCOMPILING)
    add_executable(refiii_entity_walk_test
        ${CMAKE_CURRENT_LIST_DIR}/tests/entity_walk_test.cpp
        ${CMAKE_SOURCE_DIR}/src/runtime/src/core/stated_static_world.cpp)
    target_include_directories(refiii_entity_walk_test PRIVATE
        ${CMAKE_CURRENT_LIST_DIR}/src
        ${CMAKE_SOURCE_DIR}/src/runtime/include
        ${CMAKE_SOURCE_DIR}/src/hostcore/include)
    # Beside its build files, never in the staged library directory.
    set_target_properties(refiii_entity_walk_test PROPERTIES RUNTIME_OUTPUT_DIRECTORY ${CMAKE_CURRENT_BINARY_DIR})
    add_custom_command(TARGET refiii_entity_walk_test POST_BUILD
        COMMAND refiii_entity_walk_test
        COMMENT "Fable 3 entity walk: span reads against per-field reads")

    # The animation-state walk (anim_walk.h) likewise, against anim_feed.cpp's per-field reads.
    add_executable(refiii_anim_state_test ${CMAKE_CURRENT_LIST_DIR}/tests/anim_state_test.cpp)
    target_include_directories(refiii_anim_state_test PRIVATE
        ${CMAKE_CURRENT_LIST_DIR}/src
        ${CMAKE_SOURCE_DIR}/src/runtime/include
        ${CMAKE_SOURCE_DIR}/src/hostcore/include)
    set_target_properties(refiii_anim_state_test PROPERTIES RUNTIME_OUTPUT_DIRECTORY ${CMAKE_CURRENT_BINARY_DIR})
    add_custom_command(TARGET refiii_anim_state_test POST_BUILD
        COMMAND refiii_anim_state_test
        COMMENT "Fable 3 animation state: span reads against per-field reads")

    # The hooks' rules that are plain headers (Fable3/src/hooks/src), likewise: the hooks themselves
    # are only built where a game image is, these run in every build.
    add_executable(refiii_credits_roll_rule_test ${CMAKE_CURRENT_LIST_DIR}/tests/credits_roll_rule_test.cpp)
    target_include_directories(refiii_credits_roll_rule_test PRIVATE ${CMAKE_SOURCE_DIR}/Fable3/src/hooks/src)
    set_target_properties(refiii_credits_roll_rule_test PROPERTIES RUNTIME_OUTPUT_DIRECTORY ${CMAKE_CURRENT_BINARY_DIR})
    add_custom_command(TARGET refiii_credits_roll_rule_test POST_BUILD
        COMMAND refiii_credits_roll_rule_test
        COMMENT "Fable 3 credits roll: the init's seeds and the update's steps")

    add_executable(refiii_modal_box_rule_test ${CMAKE_CURRENT_LIST_DIR}/tests/modal_box_rule_test.cpp)
    target_include_directories(refiii_modal_box_rule_test PRIVATE ${CMAKE_SOURCE_DIR}/Fable3/src/hooks/src)
    set_target_properties(refiii_modal_box_rule_test PROPERTIES RUNTIME_OUTPUT_DIRECTORY ${CMAKE_CURRENT_BINARY_DIR})
    add_custom_command(TARGET refiii_modal_box_rule_test POST_BUILD
        COMMAND refiii_modal_box_rule_test
        COMMENT "Fable 3 pause screen message box: tracked from the game's own stores")

    add_executable(refiii_pc_extras_rule_test ${CMAKE_CURRENT_LIST_DIR}/tests/pc_extras_rule_test.cpp)
    target_include_directories(refiii_pc_extras_rule_test PRIVATE ${CMAKE_SOURCE_DIR}/Fable3/src/hooks/src)
    set_target_properties(refiii_pc_extras_rule_test PROPERTIES RUNTIME_OUTPUT_DIRECTORY ${CMAKE_CURRENT_BINARY_DIR})
    add_custom_command(TARGET refiii_pc_extras_rule_test POST_BUILD
        COMMAND refiii_pc_extras_rule_test
        COMMENT "Fable 3 PC extras: the levers' actions, refusals and Lua")

    add_executable(refiii_stated_values_test ${CMAKE_CURRENT_LIST_DIR}/tests/stated_values_test.cpp)
    target_include_directories(refiii_stated_values_test PRIVATE ${CMAKE_SOURCE_DIR}/Fable3/src/hooks/src)
    set_target_properties(refiii_stated_values_test PROPERTIES RUNTIME_OUTPUT_DIRECTORY ${CMAKE_CURRENT_BINARY_DIR})
    add_custom_command(TARGET refiii_stated_values_test POST_BUILD
        COMMAND refiii_stated_values_test
        COMMENT "Fable 3 UI statements: which repeats are posted")
endif()
