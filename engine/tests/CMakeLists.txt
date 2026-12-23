include(FetchContent)
include(GoogleTest)

# The checksum is the digest GitHub publishes for this release asset.
FetchContent_Declare(googletest
  URL https://github.com/google/googletest/releases/download/v1.18.0/googletest-1.18.0.tar.gz
  URL_HASH SHA256=6e3191c1455468b3fc35a417fb565c1c5071aee1b7e7f85e30cf48a98d37d8b5
  DOWNLOAD_EXTRACT_TIMESTAMP FALSE
  SYSTEM)
set(BUILD_GMOCK OFF)
set(INSTALL_GTEST OFF)
FetchContent_MakeAvailable(googletest)

add_executable(engine_tests version_test.cpp layout_test.cpp graph_test.cpp)
target_link_libraries(engine_tests PRIVATE trustgraph GTest::gtest_main ${CMAKE_DL_LIBS})
target_compile_options(engine_tests PRIVATE ${TG_WARNINGS})
# The tests read the header to learn what the interface declares.
target_compile_definitions(engine_tests PRIVATE TG_HEADER_PATH="${PROJECT_SOURCE_DIR}/include/trustgraph/tg.h")
gtest_discover_tests(engine_tests)

# A plain C program that links the library: the header and the symbols work without C++.
add_executable(c_smoke c_smoke.c)
target_link_libraries(c_smoke PRIVATE trustgraph)
target_compile_options(c_smoke PRIVATE ${TG_WARNINGS})
add_test(NAME c_smoke COMMAND c_smoke)

add_test(NAME exported_symbols
  COMMAND ${CMAKE_COMMAND} -DNM=${CMAKE_NM} -DLIBRARY=$<TARGET_FILE:trustgraph>
          -P ${CMAKE_CURRENT_SOURCE_DIR}/check_exports.cmake)

# A test double for the callers of the library: graph.cpp with its statistics function renamed, and a
# failing one in its place (faulty_stats.cpp). Built to <build>/faulty/libtrustgraph.so and never installed.
add_library(trustgraph_faulty_graph OBJECT ../src/graph.cpp)
target_include_directories(trustgraph_faulty_graph PRIVATE ../include)
target_compile_definitions(trustgraph_faulty_graph PRIVATE tg_graph_stats=tg_graph_stats_replaced)
target_compile_options(trustgraph_faulty_graph PRIVATE ${TG_WARNINGS})
add_library(trustgraph_faulty SHARED faulty_stats.cpp ../src/layout.cpp)
target_link_libraries(trustgraph_faulty PRIVATE trustgraph_faulty_graph)
target_include_directories(trustgraph_faulty PRIVATE ../include)
target_compile_options(trustgraph_faulty PRIVATE ${TG_WARNINGS})
set_target_properties(trustgraph_faulty_graph trustgraph_faulty PROPERTIES
  POSITION_INDEPENDENT_CODE ON
  CXX_VISIBILITY_PRESET hidden
  VISIBILITY_INLINES_HIDDEN ON)
set_target_properties(trustgraph_faulty PROPERTIES
  OUTPUT_NAME trustgraph
  LIBRARY_OUTPUT_DIRECTORY ${CMAKE_BINARY_DIR}/faulty)
