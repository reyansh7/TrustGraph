// What every function of the C interface does at the edge (contracts/abi/abi.md sections 1 and 2).
#pragma once

#include <trustgraph/tg.h>

#include <algorithm>
#include <cstring>
#include <new>
#include <string_view>

namespace tg {

// For a struct that begins with struct_size and struct_version.
template <class T>
tg_status check_struct(const T& value) noexcept {
  if (value.struct_version != 1) return TG_VERSION_MISMATCH;
  if (value.struct_size != sizeof(T)) return TG_INVALID_ARGUMENT;
  return TG_OK;
}

// Returns `status`, first writing it and `message` if the caller gave somewhere to put them.
inline tg_status fail(tg_error* error, tg_status status, std::string_view message) noexcept {
  if (error != nullptr) {
    const std::size_t length = std::min(message.size(), sizeof error->message - 1);
    std::memcpy(error->message, message.data(), length);
    error->message[length] = '\0';
    error->code = status;
  }
  return status;
}

// Runs the body of a function: refuses an unusable error struct, and lets no exception out.
template <class Body>
tg_status boundary(tg_error* error, Body&& body) noexcept {
  if (error != nullptr) {
    // Its layout is unknown, so nothing is written into it.
    if (const tg_status status = check_struct(*error); status != TG_OK) return status;
  }
  try {
    return body();
  } catch (const std::bad_alloc&) {
    return fail(error, TG_OUT_OF_MEMORY, "allocation failed");
  } catch (...) {
    return fail(error, TG_INTERNAL, "unexpected failure");
  }
}

}  // namespace tg
