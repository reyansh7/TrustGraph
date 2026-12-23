// Test double: the real library with one function that always fails. It passes the version and layout
// checks, so it shows what a caller does when native code itself reports an error. Never shipped.
#include <cstring>

#include "trustgraph/tg.h"

extern "C" TG_API tg_status TG_CALL tg_graph_stats(const tg_graph*, tg_stats*, tg_error* error) {
  if (error != nullptr) {
    error->code = TG_INTERNAL;
    std::strncpy(error->message, "injected failure", sizeof(error->message) - 1);
    error->message[sizeof(error->message) - 1] = '\0';
  }
  return TG_INTERNAL;
}
