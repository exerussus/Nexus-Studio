# nx_texenc: the texture import step of the build, a host-only shared library the build tool loads (never in an app).
# cmake --workflow --preset texenc-win-x64 (Windows) or texenc-linux-x64; output: build/texenc/<preset>/.
cmake_minimum_required(VERSION 3.25)
project(nx_texenc C CXX)

set(CMAKE_C_STANDARD 11)
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)

include(FetchContent)
set(FETCHCONTENT_UPDATES_DISCONNECTED ON CACHE BOOL "" FORCE)
# stb (image decoding), the same pinned commit as the core
FetchContent_Declare(stb
    GIT_REPOSITORY https://github.com/nothings/stb.git
    GIT_TAG 21866938dc8288aec83f31bb02e655a0d3847cd7
    SOURCE_SUBDIR nx-sources-only)
# stb_image_resize2 (MIT or public domain), pinned commit
FetchContent_Declare(stb_image_resize
    GIT_REPOSITORY https://github.com/nothings/stb_image_resize.git
    GIT_TAG a4f303e34a92d1410d510cbe85a1781ce4b8c9fd
    SOURCE_SUBDIR nx-sources-only)
# rgbcx (BC1/BC3) and bc7enc (BC7) by Rich Geldreich (MIT or public domain), pinned commit
FetchContent_Declare(bc7enc
    GIT_REPOSITORY https://github.com/richgel999/bc7enc.git
    GIT_TAG f66c2e489b07138f2673a2fb3d27c1aa1d565c48
    SOURCE_SUBDIR nx-sources-only)
# sources only: SOURCE_SUBDIR names a folder without a CMakeLists.txt, so nothing of theirs is built
FetchContent_MakeAvailable(stb stb_image_resize bc7enc)

add_library(nx_texenc SHARED
    nx_texenc.cpp
    nx_astc_enc.c
    ../src/nx_astc.c
    "${bc7enc_SOURCE_DIR}/bc7enc.c"
    "${bc7enc_SOURCE_DIR}/bc7decomp.cpp")
target_include_directories(nx_texenc PRIVATE
    .
    ../src
    "${stb_SOURCE_DIR}"
    "${stb_image_resize_SOURCE_DIR}"
    "${bc7enc_SOURCE_DIR}")
set_target_properties(nx_texenc PROPERTIES C_VISIBILITY_PRESET hidden CXX_VISIBILITY_PRESET hidden PREFIX "")
if(MSVC)
    target_compile_options(nx_texenc PRIVATE /O2 /W3)
    set_source_files_properties("${bc7enc_SOURCE_DIR}/bc7enc.c" "${bc7enc_SOURCE_DIR}/bc7decomp.cpp" PROPERTIES COMPILE_OPTIONS "/W0")
else()
    target_compile_options(nx_texenc PRIVATE -O2)
    set_source_files_properties("${bc7enc_SOURCE_DIR}/bc7enc.c" "${bc7enc_SOURCE_DIR}/bc7decomp.cpp" PROPERTIES COMPILE_OPTIONS "-w")
endif()
