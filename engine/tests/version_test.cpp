#include <dlfcn.h>
#include <gtest/gtest.h>
#include <trustgraph/tg.h>

#include "header.hpp"

namespace {

std::vector<std::string> declared_functions() {
  std::vector<std::string> names;
  for (const auto& match : header_matches(R"(TG_API [\w ]+\*? ?TG_CALL (tg_\w+)\()")) names.push_back(match[0]);
  return names;
}

TEST(Version, PartialLibraryReportsMajorZero) {
  EXPECT_EQ(tg_abi_version(), TG_ABI_PARTIAL);
  EXPECT_EQ(tg_abi_version() >> 16, 0u);
  EXPECT_EQ(tg_abi_version() & 0xFFFFu, 1u);
}

// The library may claim ABI 1.0 only when every function the header declares can be found in it.
TEST(Version, ClaimsTheFullAbiOnlyWhenEveryFunctionIsExported) {
  const auto names = declared_functions();
  ASSERT_EQ(names.size(), 23u) << "the pattern no longer finds every declaration";

  std::size_t missing = 0;
  for (const auto& name : names) {
    if (dlsym(RTLD_DEFAULT, name.c_str()) == nullptr) ++missing;
  }

  const std::uint32_t full = (TG_ABI_MAJOR << 16) | TG_ABI_MINOR;
  if (missing == 0) {
    EXPECT_EQ(tg_abi_version(), full);
  } else {
    EXPECT_EQ(tg_abi_version(), TG_ABI_PARTIAL) << missing << " declared functions are missing";
  }
}

}  // namespace
