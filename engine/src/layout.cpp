// The version and layout a caller checks before it trusts anything else (contracts/abi/abi.md section 1).
#include <trustgraph/tg.h>

#include <cstddef>
#include <cstdint>
#include <cstring>
#include <iterator>

namespace {

#define SIZE(t) static_cast<std::uint32_t>(sizeof(t))
#define AT(t, m) static_cast<std::uint32_t>(offsetof(t, m))

// For each struct in the order tg.h asserts sizes: its size, then its offsets in the order asserted there.
// clang-format off
constexpr std::uint32_t kLayout[] = {
  SIZE(tg_id),
  SIZE(tg_amount), AT(tg_amount, lo), AT(tg_amount, hi),
  SIZE(tg_error), AT(tg_error, struct_size), AT(tg_error, struct_version), AT(tg_error, code),
      AT(tg_error, reserved0), AT(tg_error, message),
  SIZE(tg_edge), AT(tg_edge, transfer_id), AT(tg_edge, source_id), AT(tg_edge, destination_id), AT(tg_edge, asset_id),
      AT(tg_edge, amount), AT(tg_edge, occurred_at_us), AT(tg_edge, block_number), AT(tg_edge, transaction_index),
      AT(tg_edge, log_index), AT(tg_edge, chain_id), AT(tg_edge, flags), AT(tg_edge, reserved0),
  SIZE(tg_reversal), AT(tg_reversal, original_id), AT(tg_reversal, reversal_id),
  SIZE(tg_interval), AT(tg_interval, transfer_id), AT(tg_interval, stream_code), AT(tg_interval, reserved0),
      AT(tg_interval, from_version), AT(tg_interval, to_version),
  SIZE(tg_watermark), AT(tg_watermark, stream_code), AT(tg_watermark, reserved0), AT(tg_watermark, version),
  SIZE(tg_node), AT(tg_node, account_id), AT(tg_node, depth), AT(tg_node, component), AT(tg_node, flags),
      AT(tg_node, reserved0),
  SIZE(tg_path), AT(tg_path, first_step), AT(tg_path, length), AT(tg_path, reserved0),
  SIZE(tg_graph_options), AT(tg_graph_options, struct_size), AT(tg_graph_options, struct_version),
      AT(tg_graph_options, max_edges), AT(tg_graph_options, max_accounts), AT(tg_graph_options, memory_budget_bytes),
  SIZE(tg_batch), AT(tg_batch, struct_size), AT(tg_batch, struct_version), AT(tg_batch, stream_code),
      AT(tg_batch, reserved0), AT(tg_batch, stream_version), AT(tg_batch, edges), AT(tg_batch, edge_count),
      AT(tg_batch, retracted), AT(tg_batch, retracted_count), AT(tg_batch, reversals), AT(tg_batch, reversal_count),
  SIZE(tg_load), AT(tg_load, struct_size), AT(tg_load, struct_version), AT(tg_load, edges), AT(tg_load, edge_count),
      AT(tg_load, intervals), AT(tg_load, interval_count), AT(tg_load, reversals), AT(tg_load, reversal_count),
      AT(tg_load, marks), AT(tg_load, mark_count),
  SIZE(tg_view), AT(tg_view, struct_size), AT(tg_view, struct_version), AT(tg_view, marks), AT(tg_view, mark_count),
  SIZE(tg_limits), AT(tg_limits, struct_size), AT(tg_limits, struct_version), AT(tg_limits, max_hops),
      AT(tg_limits, max_nodes), AT(tg_limits, max_edges), AT(tg_limits, max_paths), AT(tg_limits, work_budget),
      AT(tg_limits, timeout_us),
  SIZE(tg_filter), AT(tg_filter, struct_size), AT(tg_filter, struct_version), AT(tg_filter, asset_id),
      AT(tg_filter, from_us), AT(tg_filter, to_us), AT(tg_filter, flags), AT(tg_filter, direction), AT(tg_filter, hubs),
      AT(tg_filter, hub_count),
  SIZE(tg_cycle_params), AT(tg_cycle_params, struct_size), AT(tg_cycle_params, struct_version),
      AT(tg_cycle_params, max_length), AT(tg_cycle_params, tolerance_bps), AT(tg_cycle_params, window_us),
  SIZE(tg_summary), AT(tg_summary, struct_size), AT(tg_summary, struct_version), AT(tg_summary, node_count),
      AT(tg_summary, edge_count), AT(tg_summary, path_count), AT(tg_summary, path_step_count),
      AT(tg_summary, interval_count), AT(tg_summary, reversal_count), AT(tg_summary, truncated),
      AT(tg_summary, limits_hit),
  SIZE(tg_stats), AT(tg_stats, struct_size), AT(tg_stats, struct_version), AT(tg_stats, edge_count),
      AT(tg_stats, account_count), AT(tg_stats, interval_count), AT(tg_stats, memory_bytes), AT(tg_stats, poisoned),
      AT(tg_stats, reserved0),
};
// clang-format on

constexpr std::uint32_t kCount = static_cast<std::uint32_t>(std::size(kLayout));
static_assert(kCount == 125, "abi.md gives the number of values");

}  // namespace

std::uint32_t tg_abi_version(void) { return TG_ABI_PARTIAL; }

tg_status tg_layout_info(std::uint32_t* sizes, std::uint32_t capacity, std::uint32_t* count) {
  if (count == nullptr) return TG_INVALID_ARGUMENT;
  *count = kCount;
  if (capacity < kCount) return TG_BUFFER_TOO_SMALL;
  if (sizes == nullptr) return TG_INVALID_ARGUMENT;
  std::memcpy(sizes, kLayout, sizeof kLayout);
  return TG_OK;
}
