/*
 * Trust Graph engine C interface, ABI 1.0. Behaviour: contracts/abi/abi.md.
 *
 * Ownership: inputs are copied and never retained. A tg_graph, tg_result or tg_cancel belongs to the
 * caller until passed to its destroy function. Array elements carry no struct_size; their layout is
 * fixed here and can be checked at run time with tg_layout_info.
 */
#ifndef TRUSTGRAPH_TG_H
#define TRUSTGRAPH_TG_H
#include <stddef.h>
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#define TG_CHECK(cond, text) static_assert(cond, text)
#else
#define TG_CHECK(cond, text) _Static_assert(cond, text)
#endif
#define TG_ASSERT_SIZE(t, n) TG_CHECK(sizeof(t) == (n), #t " size")

#if defined(_WIN32)
#define TG_CALL __cdecl
#ifdef TG_BUILD
#define TG_API __declspec(dllexport)
#else
#define TG_API __declspec(dllimport)
#endif
#else
#define TG_CALL
#define TG_API __attribute__((visibility("default")))
#endif

#define TG_ABI_MAJOR 1u
#define TG_ABI_MINOR 0u
/* A library that does not yet export every function below reports this instead, so a caller built for
 * TG_ABI_MAJOR.TG_ABI_MINOR refuses it. See abi.md section 1. */
#define TG_ABI_PARTIAL ((0u << 16) | 1u)

typedef int32_t tg_status;
enum {
  TG_OK = 0,
  TG_INVALID_ARGUMENT,
  TG_VERSION_MISMATCH,
  TG_VIEW_NOT_APPLIED,
  TG_OUT_OF_MEMORY,
  TG_LIMIT_EXCEEDED,
  TG_CANCELLED,
  TG_BUFFER_TOO_SMALL,
  TG_POISONED,
  TG_INTERNAL
};

#define TG_OPEN UINT64_MAX         /* tg_interval.to_version of an interval that is still open */
#define TG_NO_TOLERANCE UINT32_MAX /* tg_cycle_params.tolerance_bps: no amount test */
enum { TG_STREAM_LEDGER = 1, TG_STREAM_REFERENCE = 2, TG_STREAM_CHAIN_1 = 3 };
enum { TG_EDGE_AMOUNT_OUT_OF_RANGE = 1, TG_EDGE_IS_REVERSAL = 2, TG_EDGE_REVERSED_IN_VIEW = 4 };
enum {
  TG_FILTER_INCLUDE_ZERO = 1,
  TG_FILTER_INCLUDE_REVERSED = 2,
  TG_FILTER_BY_ASSET = 4,
  TG_FILTER_EXPAND_HUBS = 8,
  TG_FILTER_BY_TIME = 16
};
enum { TG_DIR_OUT = 1, TG_DIR_IN = 2, TG_DIR_BOTH = 3 };
enum { TG_PATH_STATIC = 1, TG_PATH_TEMPORAL = 2 };
enum { TG_COMPONENTS_WEAK = 1, TG_COMPONENTS_STRONG = 2 };
enum { TG_HIT_NODES = 1, TG_HIT_EDGES = 2, TG_HIT_PATHS = 4, TG_HIT_WORK = 8, TG_HIT_TIMEOUT = 16 };

typedef struct tg_id {
  uint8_t bytes[16];
} tg_id; /* RFC 9562 byte order */
typedef struct tg_amount {
  uint64_t lo, hi;
} tg_amount;

typedef struct tg_error {
  uint32_t struct_size, struct_version;
  int32_t code;
  uint32_t reserved0;
  char message[240];
} tg_error;

/* Array elements: no struct_size; layout is checked once through tg_layout_info. */
typedef struct tg_edge {
  tg_id transfer_id, source_id, destination_id, asset_id;
  tg_amount amount;
  int64_t occurred_at_us;
  uint64_t block_number;
  uint32_t transaction_index, log_index;
  uint64_t chain_id;
  uint32_t flags, reserved0;
} tg_edge;
typedef struct tg_reversal {
  tg_id original_id, reversal_id;
} tg_reversal;
typedef struct tg_interval {
  tg_id transfer_id;
  uint32_t stream_code, reserved0;
  uint64_t from_version, to_version;
} tg_interval;
typedef struct tg_watermark {
  uint32_t stream_code, reserved0;
  uint64_t version;
} tg_watermark;
typedef struct tg_node {
  tg_id account_id;
  uint32_t depth, component, flags, reserved0;
} tg_node;
typedef struct tg_path {
  uint64_t first_step;
  uint32_t length, reserved0;
} tg_path;

/* Parameter structs: the caller sets struct_size and struct_version. */
typedef struct tg_graph_options {
  uint32_t struct_size, struct_version;
  uint64_t max_edges, max_accounts, memory_budget_bytes;
} tg_graph_options;
typedef struct tg_batch {
  uint32_t struct_size, struct_version, stream_code, reserved0;
  uint64_t stream_version;
  const tg_edge* edges;
  uint64_t edge_count;
  const tg_id* retracted;
  uint64_t retracted_count;
  const tg_reversal* reversals;
  uint64_t reversal_count;
} tg_batch;
typedef struct tg_load {
  uint32_t struct_size, struct_version;
  const tg_edge* edges;
  uint64_t edge_count;
  const tg_interval* intervals;
  uint64_t interval_count;
  const tg_reversal* reversals;
  uint64_t reversal_count;
  const tg_watermark* marks;
  uint64_t mark_count;
} tg_load;
typedef struct tg_view {
  uint32_t struct_size, struct_version;
  const tg_watermark* marks;
  uint64_t mark_count;
} tg_view;
typedef struct tg_limits {
  uint32_t struct_size, struct_version, max_hops, max_nodes, max_edges, max_paths;
  uint64_t work_budget;
  int64_t timeout_us;
} tg_limits;
typedef struct tg_filter {
  uint32_t struct_size, struct_version;
  tg_id asset_id;
  int64_t from_us, to_us; /* from inclusive, to exclusive; read only with TG_FILTER_BY_TIME */
  uint32_t flags, direction;
  const tg_id* hubs;
  uint64_t hub_count;
} tg_filter;
typedef struct tg_cycle_params {
  uint32_t struct_size, struct_version, max_length, tolerance_bps;
  int64_t window_us;
} tg_cycle_params;
typedef struct tg_summary {
  uint32_t struct_size, struct_version;
  uint64_t node_count, edge_count, path_count, path_step_count, interval_count, reversal_count;
  uint32_t truncated, limits_hit;
} tg_summary;
typedef struct tg_stats {
  uint32_t struct_size, struct_version;
  uint64_t edge_count, account_count, interval_count, memory_bytes;
  uint32_t poisoned, reserved0;
} tg_stats;

/* Layout on x86-64 and AArch64. A change here is a change of ABI. */
/* clang-format off */
TG_ASSERT_SIZE(tg_id, 16);          TG_ASSERT_SIZE(tg_amount, 16);        TG_ASSERT_SIZE(tg_error, 256);
TG_ASSERT_SIZE(tg_edge, 120);       TG_ASSERT_SIZE(tg_reversal, 32);      TG_ASSERT_SIZE(tg_interval, 40);
TG_ASSERT_SIZE(tg_watermark, 16);   TG_ASSERT_SIZE(tg_node, 32);          TG_ASSERT_SIZE(tg_path, 16);
TG_ASSERT_SIZE(tg_graph_options, 32); TG_ASSERT_SIZE(tg_batch, 72);       TG_ASSERT_SIZE(tg_load, 72);
TG_ASSERT_SIZE(tg_view, 24);        TG_ASSERT_SIZE(tg_limits, 40);        TG_ASSERT_SIZE(tg_filter, 64);
TG_ASSERT_SIZE(tg_cycle_params, 24); TG_ASSERT_SIZE(tg_summary, 64);      TG_ASSERT_SIZE(tg_stats, 48);

#define TG_AT(t, m, n) TG_CHECK(offsetof(t, m) == (n), #t "." #m " offset")
TG_AT(tg_amount, lo, 0); TG_AT(tg_amount, hi, 8);
TG_AT(tg_error, struct_size, 0); TG_AT(tg_error, struct_version, 4); TG_AT(tg_error, code, 8);
TG_AT(tg_error, reserved0, 12); TG_AT(tg_error, message, 16);
TG_AT(tg_edge, transfer_id, 0); TG_AT(tg_edge, source_id, 16); TG_AT(tg_edge, destination_id, 32);
TG_AT(tg_edge, asset_id, 48); TG_AT(tg_edge, amount, 64); TG_AT(tg_edge, occurred_at_us, 80);
TG_AT(tg_edge, block_number, 88); TG_AT(tg_edge, transaction_index, 96); TG_AT(tg_edge, log_index, 100);
TG_AT(tg_edge, chain_id, 104); TG_AT(tg_edge, flags, 112); TG_AT(tg_edge, reserved0, 116);
TG_AT(tg_reversal, original_id, 0); TG_AT(tg_reversal, reversal_id, 16);
TG_AT(tg_interval, transfer_id, 0); TG_AT(tg_interval, stream_code, 16); TG_AT(tg_interval, reserved0, 20);
TG_AT(tg_interval, from_version, 24); TG_AT(tg_interval, to_version, 32);
TG_AT(tg_watermark, stream_code, 0); TG_AT(tg_watermark, reserved0, 4); TG_AT(tg_watermark, version, 8);
TG_AT(tg_node, account_id, 0); TG_AT(tg_node, depth, 16); TG_AT(tg_node, component, 20); TG_AT(tg_node, flags, 24);
TG_AT(tg_node, reserved0, 28);
TG_AT(tg_path, first_step, 0); TG_AT(tg_path, length, 8); TG_AT(tg_path, reserved0, 12);
TG_AT(tg_graph_options, struct_size, 0); TG_AT(tg_graph_options, struct_version, 4);
TG_AT(tg_graph_options, max_edges, 8); TG_AT(tg_graph_options, max_accounts, 16);
TG_AT(tg_graph_options, memory_budget_bytes, 24);
TG_AT(tg_batch, struct_size, 0); TG_AT(tg_batch, struct_version, 4); TG_AT(tg_batch, stream_code, 8);
TG_AT(tg_batch, reserved0, 12); TG_AT(tg_batch, stream_version, 16); TG_AT(tg_batch, edges, 24);
TG_AT(tg_batch, edge_count, 32); TG_AT(tg_batch, retracted, 40); TG_AT(tg_batch, retracted_count, 48);
TG_AT(tg_batch, reversals, 56); TG_AT(tg_batch, reversal_count, 64);
TG_AT(tg_load, struct_size, 0); TG_AT(tg_load, struct_version, 4); TG_AT(tg_load, edges, 8);
TG_AT(tg_load, edge_count, 16); TG_AT(tg_load, intervals, 24); TG_AT(tg_load, interval_count, 32);
TG_AT(tg_load, reversals, 40); TG_AT(tg_load, reversal_count, 48); TG_AT(tg_load, marks, 56);
TG_AT(tg_load, mark_count, 64);
TG_AT(tg_view, struct_size, 0); TG_AT(tg_view, struct_version, 4); TG_AT(tg_view, marks, 8);
TG_AT(tg_view, mark_count, 16);
TG_AT(tg_limits, struct_size, 0); TG_AT(tg_limits, struct_version, 4); TG_AT(tg_limits, max_hops, 8);
TG_AT(tg_limits, max_nodes, 12); TG_AT(tg_limits, max_edges, 16); TG_AT(tg_limits, max_paths, 20);
TG_AT(tg_limits, work_budget, 24); TG_AT(tg_limits, timeout_us, 32);
TG_AT(tg_filter, struct_size, 0); TG_AT(tg_filter, struct_version, 4); TG_AT(tg_filter, asset_id, 8);
TG_AT(tg_filter, from_us, 24); TG_AT(tg_filter, to_us, 32); TG_AT(tg_filter, flags, 40);
TG_AT(tg_filter, direction, 44); TG_AT(tg_filter, hubs, 48); TG_AT(tg_filter, hub_count, 56);
TG_AT(tg_cycle_params, struct_size, 0); TG_AT(tg_cycle_params, struct_version, 4);
TG_AT(tg_cycle_params, max_length, 8); TG_AT(tg_cycle_params, tolerance_bps, 12);
TG_AT(tg_cycle_params, window_us, 16);
TG_AT(tg_summary, struct_size, 0); TG_AT(tg_summary, struct_version, 4); TG_AT(tg_summary, node_count, 8);
TG_AT(tg_summary, edge_count, 16); TG_AT(tg_summary, path_count, 24); TG_AT(tg_summary, path_step_count, 32);
TG_AT(tg_summary, interval_count, 40); TG_AT(tg_summary, reversal_count, 48); TG_AT(tg_summary, truncated, 56);
TG_AT(tg_summary, limits_hit, 60);
TG_AT(tg_stats, struct_size, 0); TG_AT(tg_stats, struct_version, 4); TG_AT(tg_stats, edge_count, 8);
TG_AT(tg_stats, account_count, 16); TG_AT(tg_stats, interval_count, 24); TG_AT(tg_stats, memory_bytes, 32);
TG_AT(tg_stats, poisoned, 40); TG_AT(tg_stats, reserved0, 44);
/* clang-format on */

typedef struct tg_graph tg_graph;
typedef struct tg_result tg_result;
typedef struct tg_cancel tg_cancel;

TG_API uint32_t TG_CALL tg_abi_version(void); /* (major << 16) | minor */
TG_API tg_status TG_CALL tg_layout_info(uint32_t* sizes, uint32_t capacity, uint32_t* count);
TG_API tg_status TG_CALL tg_graph_create(const tg_graph_options* options, tg_graph** out, tg_error* error);
TG_API void TG_CALL tg_graph_destroy(tg_graph* graph);
TG_API tg_status TG_CALL tg_graph_load(tg_graph* graph, const tg_load* load, tg_error* error); /* empty graph only */
TG_API tg_status TG_CALL tg_graph_apply_batch(tg_graph* graph, const tg_batch* batch, tg_error* error);
TG_API tg_status TG_CALL tg_graph_stats(const tg_graph* graph, tg_stats* stats, tg_error* error);

TG_API tg_status TG_CALL tg_query_neighborhood(const tg_graph* graph, const tg_view* view, const tg_filter* filter,
                                               const tg_limits* limits, const tg_id* seeds, uint64_t seed_count,
                                               const tg_cancel* cancel, tg_result** out, tg_error* error);
TG_API tg_status TG_CALL tg_query_paths(const tg_graph* graph, const tg_view* view, const tg_filter* filter,
                                        const tg_limits* limits, const tg_id* source, const tg_id* target,
                                        uint32_t mode, const tg_cancel* cancel, tg_result** out, tg_error* error);
TG_API tg_status TG_CALL tg_query_cycles(const tg_graph* graph, const tg_view* view, const tg_filter* filter,
                                         const tg_limits* limits, const tg_id* account, const tg_cycle_params* params,
                                         const tg_cancel* cancel, tg_result** out, tg_error* error);
TG_API tg_status TG_CALL tg_query_components(const tg_graph* graph, const tg_view* view, const tg_filter* filter,
                                             const tg_limits* limits, uint32_t kind, const tg_cancel* cancel,
                                             tg_result** out, tg_error* error);
TG_API tg_status TG_CALL tg_query_export(const tg_graph* graph, const tg_view* view, const tg_cancel* cancel,
                                         tg_result** out, tg_error* error);

TG_API tg_status TG_CALL tg_result_info(const tg_result* result, tg_summary* summary, tg_error* error);
TG_API tg_status TG_CALL tg_result_copy_nodes(const tg_result* result, tg_node* out, uint64_t capacity,
                                              tg_error* error);
TG_API tg_status TG_CALL tg_result_copy_edges(const tg_result* result, tg_edge* out, uint64_t capacity,
                                              tg_error* error);
TG_API tg_status TG_CALL tg_result_copy_paths(const tg_result* result, tg_path* out, uint64_t capacity,
                                              tg_error* error);
TG_API tg_status TG_CALL tg_result_copy_path_steps(const tg_result* result, tg_id* out, uint64_t capacity,
                                                   tg_error* error);
TG_API tg_status TG_CALL tg_result_copy_intervals(const tg_result* result, tg_interval* out, uint64_t capacity,
                                                  tg_error* error);
TG_API tg_status TG_CALL tg_result_copy_reversals(const tg_result* result, tg_reversal* out, uint64_t capacity,
                                                  tg_error* error);
TG_API void TG_CALL tg_result_destroy(tg_result* result);

TG_API tg_status TG_CALL tg_cancel_create(tg_cancel** out, tg_error* error);
TG_API void TG_CALL tg_cancel_request(tg_cancel* cancel);
TG_API void TG_CALL tg_cancel_destroy(tg_cancel* cancel);

#ifdef __cplusplus
}
#endif
#endif
