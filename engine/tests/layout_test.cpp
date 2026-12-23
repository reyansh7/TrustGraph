#include <gtest/gtest.h>
#include <trustgraph/tg.h>

#include <algorithm>
#include <array>

#include "header.hpp"

namespace {

// For each struct in the order the header asserts sizes: its size, then its offsets in the order asserted
// (contracts/abi/abi.md section 1). Taken from the numbers written in the header.
std::vector<std::uint32_t> layout_from_header() {
  const auto sizes = header_matches(R"(TG_ASSERT_SIZE\((tg_\w+), (\d+)\);)");
  const auto offsets = header_matches(R"(TG_AT\((tg_\w+), \w+, (\d+)\);)");
  std::vector<std::uint32_t> values;
  for (const auto& size : sizes) {
    values.push_back(static_cast<std::uint32_t>(std::stoul(size[1])));
    for (const auto& offset : offsets) {
      if (offset[0] == size[0]) values.push_back(static_cast<std::uint32_t>(std::stoul(offset[1])));
    }
  }
  return values;
}

constexpr std::uint32_t kValues = 125;
constexpr std::uint32_t kUntouched = 0xDEADBEEF;

TEST(Layout, ReportsEverySizeAndOffsetTheHeaderPins) {
  const auto expected = layout_from_header();
  ASSERT_EQ(expected.size(), kValues);

  std::array<std::uint32_t, kValues> actual{};
  std::uint32_t count = 0;
  ASSERT_EQ(tg_layout_info(actual.data(), kValues, &count), TG_OK);
  EXPECT_EQ(count, kValues);
  EXPECT_EQ(std::vector<std::uint32_t>(actual.begin(), actual.end()), expected);
}

TEST(Layout, ShortBufferGetsTheCountAndNothingElse) {
  std::array<std::uint32_t, kValues> buffer;
  buffer.fill(kUntouched);
  std::uint32_t count = 0;
  EXPECT_EQ(tg_layout_info(buffer.data(), kValues - 1, &count), TG_BUFFER_TOO_SMALL);
  EXPECT_EQ(count, kValues);
  EXPECT_TRUE(std::all_of(buffer.begin(), buffer.end(), [](std::uint32_t v) { return v == kUntouched; }));
}

TEST(Layout, NullBufferWithNoCapacityAsksForTheCount) {
  std::uint32_t count = 0;
  EXPECT_EQ(tg_layout_info(nullptr, 0, &count), TG_BUFFER_TOO_SMALL);
  EXPECT_EQ(count, kValues);
}

TEST(Layout, RejectsNullPointers) {
  std::uint32_t count = 0;
  EXPECT_EQ(tg_layout_info(nullptr, kValues, &count), TG_INVALID_ARGUMENT);
  std::array<std::uint32_t, kValues> buffer{};
  EXPECT_EQ(tg_layout_info(buffer.data(), kValues, nullptr), TG_INVALID_ARGUMENT);
}

}  // namespace
