#include <stdio.h>
#include <trustgraph/tg.h>

/* Uses the library from C: create a graph, read it, destroy it. Exit status 0 means every step worked. */
int main(void) {
  tg_graph_options options = {sizeof options, 1, 10, 10, 1u << 20};
  tg_error error = {sizeof error, 1, 0, 0, {0}};
  tg_graph* graph = NULL;
  tg_stats stats = {0};
  stats.struct_size = sizeof stats;
  stats.struct_version = 1;

  if (tg_graph_create(&options, &graph, &error) != TG_OK) {
    fprintf(stderr, "create: %s\n", error.message);
    return 1;
  }
  const tg_status status = tg_graph_stats(graph, &stats, &error);
  tg_graph_destroy(graph);
  if (status != TG_OK) {
    fprintf(stderr, "stats: %s\n", error.message);
    return 1;
  }
  printf("abi %u.%u, %llu bytes\n", tg_abi_version() >> 16, tg_abi_version() & 0xFFFFu,
         (unsigned long long)stats.memory_bytes);
  return 0;
}
