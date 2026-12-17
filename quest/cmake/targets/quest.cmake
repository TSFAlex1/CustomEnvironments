include_guard()

include(${CMAKE_CURRENT_SOURCE_DIR}/cmake/targets/android-ndk.cmake)
include(${CMAKE_CURRENT_SOURCE_DIR}/cmake/qpm.cmake)

add_compile_definitions(QUEST)
# Beat Saber 1.45 and later run on Unity 6; bs-cordl then supplies UNITY_6 itself.
if(NOT (DEFINED GAME_VERSION AND GAME_VERSION VERSION_GREATER_EQUAL "1.45.0"))
        add_compile_definitions(UNITY_2021)
endif()
add_compile_definitions(NEED_UNSAFE_CSHARP)