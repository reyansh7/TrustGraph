cmake_minimum_required(VERSION 3.28)

# 0.1 while the library is partial (contracts/abi/abi.md section 1). It becomes 1.0 with the last function of tg.h.
project(trustgraph_engine VERSION 0.1.0 LANGUAGES C CXX)

set(CMAKE_C_STANDARD 11)
set(CMAKE_C_STANDARD_REQUIRED ON)
set(CMAKE_C_EXTENSIONS OFF)
set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)
# No C++ modules here, and scanning for them needs a tool Clang's package does not bring.
set(CMAKE_CXX_SCAN_FOR_MODULES OFF)

option(TG_SANITIZE "Build with the address and undefined behaviour sanitizers" OFF)
if(TG_SANITIZE)
  # Set before any target, so the tests and GoogleTest are instrumented too.
  add_compile_options(-fsanitize=address,undefined -fno-omit-frame-pointer -fno-sanitize-recover=all)
  add_link_options(-fsanitize=address,undefined)
endif()

set(TG_WARNINGS -Wall -Wextra -Wpedantic -Wconversion -Wshadow -Werror)

add_library(trustgraph SHARED src/graph.cpp src/layout.cpp)
target_include_directories(trustgraph PUBLIC include)
target_compile_options(trustgraph PRIVATE ${TG_WARNINGS})
set_target_properties(trustgraph PROPERTIES
  CXX_VISIBILITY_PRESET hidden
  VISIBILITY_INLINES_HIDDEN ON
  VERSION ${PROJECT_VERSION}
  SOVERSION ${PROJECT_VERSION_MAJOR}
  LINK_DEPENDS ${CMAKE_CURRENT_SOURCE_DIR}/src/exports.map)
target_link_options(trustgraph PRIVATE "LINKER:--version-script=${CMAKE_CURRENT_SOURCE_DIR}/src/exports.map")
if(NOT TG_SANITIZE)
  # Clang leaves the sanitizer runtime to the executable, so this cannot hold in a sanitizer build.
  target_link_options(trustgraph PRIVATE "LINKER:--no-undefined")
endif()

include(CTest)
if(BUILD_TESTING)
  add_subdirectory(tests)
endif()
