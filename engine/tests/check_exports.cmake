# Fails unless the library exports exactly these symbols. Add a name here when a function is implemented.
set(expected
  tg_abi_version
  tg_graph_create
  tg_graph_destroy
  tg_graph_stats
  tg_layout_info)

execute_process(COMMAND "${NM}" -D --defined-only "${LIBRARY}" OUTPUT_VARIABLE output RESULT_VARIABLE status)
if(NOT status EQUAL 0)
  message(FATAL_ERROR "nm failed on ${LIBRARY}: ${status}")
endif()

string(REGEX MATCHALL "[^\n]+" lines "${output}")
set(actual "")
foreach(line IN LISTS lines)
  # "address type name"; the version script's own marker has type A.
  if(line MATCHES "^[0-9a-f]+ ([A-Za-z]) ([^ ]+)$" AND NOT CMAKE_MATCH_1 STREQUAL "A")
    list(APPEND actual "${CMAKE_MATCH_2}")
  endif()
endforeach()
list(SORT actual)
list(SORT expected)

if(NOT actual STREQUAL expected)
  message(FATAL_ERROR "exported symbols differ\n  expected: ${expected}\n  actual:   ${actual}")
endif()
