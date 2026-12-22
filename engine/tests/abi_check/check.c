/* The C interface, compiled as C. Compile only: nothing is linked. */
#include "trustgraph/tg.h"

/* Values that abi.md and the fixtures depend on. Layout is asserted by the header itself. */
TG_CHECK(TG_ABI_MAJOR == 1u && TG_ABI_MINOR == 0u, "ABI version");
TG_CHECK(TG_STREAM_LEDGER == 1 && TG_STREAM_REFERENCE == 2 && TG_STREAM_CHAIN_1 == 3, "stream codes");
TG_CHECK(TG_NO_TOLERANCE == UINT32_MAX, "no tolerance");
TG_CHECK(TG_OPEN == UINT64_MAX, "open interval");
TG_CHECK(TG_OK == 0, "success is zero");
TG_CHECK(TG_HIT_NODES == 1 && TG_HIT_EDGES == 2 && TG_HIT_PATHS == 4 && TG_HIT_WORK == 8 && TG_HIT_TIMEOUT == 16,
         "limit bits");
TG_CHECK(TG_FILTER_INCLUDE_ZERO == 1 && TG_FILTER_INCLUDE_REVERSED == 2 && TG_FILTER_BY_ASSET == 4 &&
             TG_FILTER_EXPAND_HUBS == 8 && TG_FILTER_BY_TIME == 16,
         "filter bits");

/* Every exported function, by address: a renamed or removed one fails to compile. */
typedef void (*tg_any_function)(void);
extern const tg_any_function tg_exports[];
const tg_any_function tg_exports[] = {
    (tg_any_function)tg_abi_version,
    (tg_any_function)tg_layout_info,
    (tg_any_function)tg_graph_create,
    (tg_any_function)tg_graph_destroy,
    (tg_any_function)tg_graph_load,
    (tg_any_function)tg_graph_apply_batch,
    (tg_any_function)tg_graph_stats,
    (tg_any_function)tg_query_neighborhood,
    (tg_any_function)tg_query_paths,
    (tg_any_function)tg_query_cycles,
    (tg_any_function)tg_query_components,
    (tg_any_function)tg_query_export,
    (tg_any_function)tg_result_info,
    (tg_any_function)tg_result_copy_nodes,
    (tg_any_function)tg_result_copy_edges,
    (tg_any_function)tg_result_copy_paths,
    (tg_any_function)tg_result_copy_path_steps,
    (tg_any_function)tg_result_copy_intervals,
    (tg_any_function)tg_result_copy_reversals,
    (tg_any_function)tg_result_destroy,
    (tg_any_function)tg_cancel_create,
    (tg_any_function)tg_cancel_request,
    (tg_any_function)tg_cancel_destroy,
};
