cmake_minimum_required(VERSION 3.18)

if(POLICY CMP0091)
    cmake_policy(SET CMP0091 NEW)
endif()

if(APPLE AND NOT DEFINED CMAKE_OSX_ARCHITECTURES)
    set(CMAKE_OSX_ARCHITECTURES "x86_64;arm64" CACHE STRING "" FORCE)
endif()

project(rtl_shaper LANGUAGES C CXX)

set(CMAKE_C_STANDARD 11)
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)
set(BUILD_SHARED_LIBS OFF CACHE BOOL "" FORCE)

if(MSVC)
    set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
endif()

include(FetchContent)

# SheenBidi (Apache-2.0) — UAX #9 Unicode Bidirectional Algorithm
set(SB_CONFIG_UNITY ON CACHE BOOL "" FORCE)
set(SB_CONFIG_LOG OFF CACHE BOOL "" FORCE)
FetchContent_Declare(
    SheenBidi
    GIT_REPOSITORY https://github.com/Tehreer/SheenBidi.git
    GIT_TAG        v2.7
    GIT_SHALLOW    TRUE
)
FetchContent_MakeAvailable(SheenBidi)
if(NOT TARGET SheenBidi)
    add_library(SheenBidi STATIC "${sheenbidi_SOURCE_DIR}/Source/SheenBidi.c")
    target_compile_definitions(SheenBidi PRIVATE SB_CONFIG_UNITY)
    target_include_directories(SheenBidi PUBLIC
        "${sheenbidi_SOURCE_DIR}/Headers"
        "${sheenbidi_SOURCE_DIR}/Source"
    )
endif()

# HarfBuzz (Old MIT) — Pure OpenType GSUB/GPOS shaping without FreeType dependency
set(HB_HAVE_FREETYPE OFF CACHE BOOL "" FORCE)
set(HB_HAVE_GLIB OFF CACHE BOOL "" FORCE)
set(HB_HAVE_GOBJECT OFF CACHE BOOL "" FORCE)
set(HB_HAVE_ICU OFF CACHE BOOL "" FORCE)
set(HB_HAVE_GRAPHITE2 OFF CACHE BOOL "" FORCE)
set(HB_HAVE_UNISCRIBE OFF CACHE BOOL "" FORCE)
set(HB_HAVE_DIRECTWRITE OFF CACHE BOOL "" FORCE)
set(HB_HAVE_CORETEXT OFF CACHE BOOL "" FORCE)
set(HB_BUILD_SUBSET OFF CACHE BOOL "" FORCE)
set(HB_BUILD_UTILS OFF CACHE BOOL "" FORCE)
FetchContent_Declare(
    harfbuzz
    GIT_REPOSITORY https://github.com/harfbuzz/harfbuzz.git
    GIT_TAG        10.2.0
    GIT_SHALLOW    TRUE
)
FetchContent_MakeAvailable(harfbuzz)

add_library(rtl_shaper SHARED
    rtl_shaper.cpp
    rtl_shaper.h
)

target_compile_definitions(rtl_shaper PRIVATE RTL_SHAPER_EXPORTS)
target_include_directories(rtl_shaper PRIVATE
    "${CMAKE_CURRENT_SOURCE_DIR}"
    "${harfbuzz_SOURCE_DIR}/src"
    "${sheenbidi_SOURCE_DIR}/Headers"
)
target_link_libraries(rtl_shaper PRIVATE
    harfbuzz
    SheenBidi
)

if(UNIX AND NOT APPLE)
    set_target_properties(rtl_shaper PROPERTIES
        C_VISIBILITY_PRESET hidden
        CXX_VISIBILITY_PRESET hidden
        VISIBILITY_INLINES_HIDDEN ON
    )
    target_link_options(rtl_shaper PRIVATE -static-libstdc++ -static-libgcc)
elseif(APPLE)
    set_target_properties(rtl_shaper PROPERTIES
        MACOSX_RPATH ON
        C_VISIBILITY_PRESET hidden
        CXX_VISIBILITY_PRESET hidden
        VISIBILITY_INLINES_HIDDEN ON
    )
endif()

add_executable(rtl_shaper_smoke rtl_shaper_smoke.cpp)
target_include_directories(rtl_shaper_smoke PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}")
target_link_libraries(rtl_shaper_smoke PRIVATE rtl_shaper)
if(UNIX AND NOT APPLE)
    set_target_properties(rtl_shaper_smoke PROPERTIES BUILD_RPATH "$ORIGIN")
elseif(APPLE)
    set_target_properties(rtl_shaper_smoke PROPERTIES BUILD_RPATH "@loader_path")
endif()
