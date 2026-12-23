#include <trustgraph/tg.h>

#include <cstdint>

#include "boundary.hpp"

// The graph holds no transfers yet: loading and applying them arrive with their functions.
struct tg_graph {
  tg_graph_options options;
};

namespace {

// Accounts and edges are numbered with 32 bits, and one value is kept to mean "none".
constexpr std::uint64_t kMaxCapacity = 0xFFFFFFFEu;

bool is_capacity(std::uint64_t value) noexcept { return value > 0 && value <= kMaxCapacity; }

}  // namespace

tg_status tg_graph_create(const tg_graph_options* options, tg_graph** out, tg_error* error) {
  if (out != nullptr) *out = nullptr;
  return tg::boundary(error, [&]() -> tg_status {
    if (options == nullptr || out == nullptr) {
      return tg::fail(error, TG_INVALID_ARGUMENT, "options and out are required");
    }
    if (const tg_status status = tg::check_struct(*options); status != TG_OK) {
      return tg::fail(error, status, "unusable tg_graph_options");
    }
    if (!is_capacity(options->max_edges) || !is_capacity(options->max_accounts) || options->memory_budget_bytes == 0) {
      return tg::fail(error, TG_INVALID_ARGUMENT, "a capacity is out of range");
    }
    if (options->memory_budget_bytes < sizeof(tg_graph)) {
      return tg::fail(error, TG_LIMIT_EXCEEDED, "the memory budget cannot hold an empty graph");
    }
    *out = new tg_graph{*options};
    return TG_OK;
  });
}

void tg_graph_destroy(tg_graph* graph) { delete graph; }

tg_status tg_graph_stats(const tg_graph* graph, tg_stats* stats, tg_error* error) {
  return tg::boundary(error, [&]() -> tg_status {
    if (graph == nullptr || stats == nullptr) {
      return tg::fail(error, TG_INVALID_ARGUMENT, "graph and stats are required");
    }
    if (const tg_status status = tg::check_struct(*stats); status != TG_OK) {
      return tg::fail(error, status, "unusable tg_stats");
    }
    *stats = tg_stats{};
    stats->struct_size = sizeof(tg_stats);
    stats->struct_version = 1;
    stats->memory_bytes = sizeof(tg_graph);
    return TG_OK;
  });
}
