# Nexus Studio native core: one static library (nx_core) over SDL3 and sokol_gfx.
# Configure and build through presets: cmake --workflow --preset win-x64 (see CMakePresets.json).
cmake_minimum_required(VERSION 3.25)
project(nx_core C)

set(CMAKE_C_STANDARD 11)
set(CMAKE_C_STANDARD_REQUIRED ON)

include(FetchContent)
# sources are fetched once per build folder (build/native/<preset>/_deps); no network on rebuilds
set(FETCHCONTENT_UPDATES_DISCONNECTED ON CACHE BOOL "" FORCE)

# SDL 3.4.22 (commit 4efb4a0d95e8187a77f2574d197e6843e483c5bf)
FetchContent_Declare(SDL3
    GIT_REPOSITORY https://github.com/libsdl-org/SDL.git
    GIT_TAG release-3.4.22
    GIT_SHALLOW TRUE)
# sokol, pinned commit
# + patches/sokol-formats.patch: BC1 sRGB, ASTC 5x5 / 6x6 / 8x8 (formats the texture import step makes),
#   ASTC found by its native GLES name; the patch's hash is in the command, so a changed patch is applied again
file(SHA256 "${CMAKE_CURRENT_SOURCE_DIR}/patches/sokol-formats.patch" NX_SOKOL_PATCH_HASH)
FetchContent_Declare(sokol
    GIT_REPOSITORY https://github.com/floooh/sokol.git
    GIT_TAG 51ef5c64c42898a9113564830f0a93457cbff426
    PATCH_COMMAND "${CMAKE_COMMAND}" "-DPATCH=${CMAKE_CURRENT_SOURCE_DIR}/patches/sokol-formats.patch"
        "-DPATCH_HASH=${NX_SOKOL_PATCH_HASH}" -P "${CMAKE_CURRENT_SOURCE_DIR}/patches/apply.cmake")
# stb (image decoding), pinned commit
FetchContent_Declare(stb
    GIT_REPOSITORY https://github.com/nothings/stb.git
    GIT_TAG 21866938dc8288aec83f31bb02e655a0d3847cd7)

if(ANDROID)
    # SDLActivity loads libSDL3.so itself, so SDL stays a shared library on Android
    set(SDL_SHARED ON CACHE BOOL "" FORCE)
    set(SDL_STATIC OFF CACHE BOOL "" FORCE)
else()
    set(SDL_SHARED OFF CACHE BOOL "" FORCE)
    set(SDL_STATIC ON CACHE BOOL "" FORCE)
endif()
set(SDL_TEST_LIBRARY OFF CACHE BOOL "" FORCE)
set(SDL_TESTS OFF CACHE BOOL "" FORCE)
set(SDL_EXAMPLES OFF CACHE BOOL "" FORCE)
set(SDL_INSTALL OFF CACHE BOOL "" FORCE)
# graphics go through sokol; SDL's own renderers and GPU API are not needed
set(SDL_GPU OFF CACHE BOOL "" FORCE)
set(SDL_RENDER OFF CACHE BOOL "" FORCE)
set(SDL_CAMERA OFF CACHE BOOL "" FORCE)
# the core needs only video and events: sound, vibration, gamepads, sensors and the rest come with their modules
option(NX_AUDIO "Audio module: SDL's audio and nx_audio (a native variant of its own, see CMakePresets.json)" OFF)
foreach(sub JOYSTICK HAPTIC HIDAPI POWER SENSOR DIALOG TRAY)
    set(SDL_${sub} OFF CACHE BOOL "" FORCE)
endforeach()
set(SDL_AUDIO ${NX_AUDIO} CACHE BOOL "" FORCE)

FetchContent_MakeAvailable(SDL3 sokol stb)
if(ANDROID)
    # shipped inside the APK: no symbol tables (the dynamic symbols stay)
    target_link_options(SDL3-shared PRIVATE "-Wl,--strip-all")
endif()

# ---- shaders: GLSL with sokol-shdc annotations -> C headers for every backend ----
find_program(SOKOL_SHDC sokol-shdc REQUIRED)
set(NX_SHADER_DIR "${CMAKE_CURRENT_BINARY_DIR}/shaders")
file(MAKE_DIRECTORY "${NX_SHADER_DIR}")
set(NX_SHADER_HEADERS)
foreach(shader ui mesh blit)
    set(src "${CMAKE_CURRENT_SOURCE_DIR}/shaders/${shader}.glsl")
    set(out "${NX_SHADER_DIR}/${shader}.glsl.h")
    add_custom_command(
        OUTPUT "${out}"
        COMMAND "${SOKOL_SHDC}" --input "${src}" --output "${out}" --slang hlsl5:glsl300es:glsl410 --format sokol
        DEPENDS "${src}"
        COMMENT "sokol-shdc ${shader}.glsl")
    list(APPEND NX_SHADER_HEADERS "${out}")
endforeach()
add_custom_target(nx_shaders DEPENDS ${NX_SHADER_HEADERS})

# ---- the core ----
add_library(nx_core STATIC src/nx_core.c src/nx_sokol.c src/nx_image.c src/nx_astc.c)
add_dependencies(nx_core nx_shaders)
if(NX_AUDIO)
    target_sources(nx_core PRIVATE src/nx_audio.c src/nx_vorbis.c)
    # third-party code: its warnings are not ours
    if(MSVC)
        set_source_files_properties(src/nx_vorbis.c PROPERTIES COMPILE_OPTIONS "/W0")
    else()
        set_source_files_properties(src/nx_vorbis.c PROPERTIES COMPILE_OPTIONS "-w")
    endif()
endif()
target_include_directories(nx_core
    PUBLIC include
    PRIVATE "${NX_SHADER_DIR}" "${sokol_SOURCE_DIR}" "${stb_SOURCE_DIR}" src)
if(ANDROID)
    target_link_libraries(nx_core PUBLIC SDL3::SDL3-shared GLESv3 EGL log android)
else()
    target_link_libraries(nx_core PUBLIC SDL3::SDL3-static)
endif()
if(MSVC)
    target_compile_options(nx_core PRIVATE /W4 /wd4201)
else()
    target_compile_options(nx_core PRIVATE -Wall -Wextra -Wno-missing-field-initializers)
endif()

# ---- what the .NET build needs to link the core in: generated MSBuild props ----
if(WIN32)
    set(NX_SYSTEM_LIBS setupapi winmm imm32 version ole32 oleaut32 shell32 user32 gdi32 advapi32 cfgmgr32 uuid d3d11 dxgi dxguid)
    set(NX_LINK_ITEMS "    <NativeLibrary Include=\"$<TARGET_FILE:nx_core>\" />\n    <NativeLibrary Include=\"$<TARGET_FILE:SDL3::SDL3-static>\" />\n")
    foreach(lib ${NX_SYSTEM_LIBS})
        string(APPEND NX_LINK_ITEMS "    <LinkerArg Include=\"${lib}.lib\" />\n")
    endforeach()
elseif(ANDROID)
    # clang gets these unquoted from NativeLibrary, so paths with spaces go through LinkerArg with quotes
    set(NX_LINK_ITEMS "    <LinkerArg Include=\"&quot;$<TARGET_FILE:nx_core>&quot;\" />\n    <LinkerArg Include=\"&quot;$<TARGET_FILE:SDL3::SDL3-shared>&quot;\" />\n    <LinkerArg Include=\"-lGLESv3\" />\n    <LinkerArg Include=\"-lEGL\" />\n    <LinkerArg Include=\"-llog\" />\n    <LinkerArg Include=\"-landroid\" />\n    <NxSdlShared Include=\"$<TARGET_FILE:SDL3::SDL3-shared>\" />\n")
else()
    set(NX_LINK_ITEMS "    <NativeLibrary Include=\"$<TARGET_FILE:nx_core>\" />\n    <NativeLibrary Include=\"$<TARGET_FILE:SDL3::SDL3-static>\" />\n")
endif()
# Release only: the managed build links the Release libraries
file(GENERATE OUTPUT "${CMAKE_BINARY_DIR}/nx_link.props" CONTENT
"<!-- Generated by native/CMakeLists.txt -->
<Project>
  <ItemGroup>
    <DirectPInvoke Include=\"nx_core\" />
${NX_LINK_ITEMS}  </ItemGroup>
</Project>
" CONDITION "$<CONFIG:Release>")
