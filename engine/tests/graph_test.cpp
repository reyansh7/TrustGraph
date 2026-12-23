#include <gtest/gtest.h>
#include <trustgraph/tg.h>

#include <cstdlib>
#include <cstring>
#include <memory>
#include <new>
#include <thread>
#include <vector>

// The test program replaces the global allocator, which the library uses too, so one allocation can be made to fail.
// Every non-aligned form is replaced: a mix would hand memory from one allocator to another.
namespace {
thread_local bool fail_next_allocation = false;

void* allocate(std::size_t size) noexcept {
  if (fail_next_allocation) {
    fail_next_allocation = false;
    return nullptr;
  }
  return std::malloc(size == 0 ? 1 : size);
}

void* allocate_or_throw(std::size_t size) {
  if (void* memory = allocate(size)) return memory;
  throw std::bad_alloc();
}
}  // namespace

// Not inlined: GCC would otherwise see free() meet a pointer from new and warn, though both are replaced here.
#define TEST_ALLOCATOR __attribute__((noinline))
TEST_ALLOCATOR void* operator new(std::size_t size) { return allocate_or_throw(size); }
TEST_ALLOCATOR void* operator new[](std::size_t size) { return allocate_or_throw(size); }
TEST_ALLOCATOR void* operator new(std::size_t size, const std::nothrow_t&) noexcept { return allocate(size); }
TEST_ALLOCATOR void* operator new[](std::size_t size, const std::nothrow_t&) noexcept { return allocate(size); }
TEST_ALLOCATOR void operator delete(void* memory) noexcept { std::free(memory); }
TEST_ALLOCATOR void operator delete[](void* memory) noexcept { std::free(memory); }
TEST_ALLOCATOR void operator delete(void* memory, std::size_t) noexcept { std::free(memory); }
TEST_ALLOCATOR void operator delete[](void* memory, std::size_t) noexcept { std::free(memory); }
TEST_ALLOCATOR void operator delete(void* memory, const std::nothrow_t&) noexcept { std::free(memory); }
TEST_ALLOCATOR void operator delete[](void* memory, const std::nothrow_t&) noexcept { std::free(memory); }

namespace {

constexpr std::uint64_t kMaxCapacity = 0xFFFFFFFEu;  // 2^32 - 2

tg_graph_options valid_options() {
  tg_graph_options options{};
  options.struct_size = sizeof options;
  options.struct_version = 1;
  options.max_edges = 1000;
  options.max_accounts = 100;
  options.memory_budget_bytes = 1u << 20;
  return options;
}

tg_error fresh_error() {
  tg_error error{};
  error.struct_size = sizeof error;
  error.struct_version = 1;
  return error;
}

tg_stats garbage_stats() {
  tg_stats stats;
  std::memset(&stats, 0xAB, sizeof stats);
  stats.struct_size = sizeof stats;
  stats.struct_version = 1;
  return stats;
}

struct Destroy {
  void operator()(tg_graph* graph) const { tg_graph_destroy(graph); }
};
using Graph = std::unique_ptr<tg_graph, Destroy>;

tg_status create(const tg_graph_options& options, Graph& graph, tg_error* error = nullptr) {
  tg_graph* raw = nullptr;
  const tg_status status = tg_graph_create(&options, &raw, error);
  graph.reset(raw);
  return status;
}

// A refused call leaves `*out` null, returns the status and writes the same status and a message.
void expect_create_refused(const tg_graph_options* options, tg_status expected) {
  tg_graph* out = reinterpret_cast<tg_graph*>(0x1);
  tg_error error = fresh_error();
  EXPECT_EQ(tg_graph_create(options, &out, &error), expected);
  EXPECT_EQ(out, nullptr);
  EXPECT_EQ(error.code, expected);
  EXPECT_NE(error.message[0], '\0');
  EXPECT_LT(::strnlen(error.message, sizeof error.message), sizeof error.message);
}

TEST(Create, AcceptsValidOptions) {
  Graph graph;
  tg_error error = fresh_error();
  EXPECT_EQ(create(valid_options(), graph, &error), TG_OK);
  EXPECT_NE(graph, nullptr);
  EXPECT_EQ(error.code, TG_OK) << "success writes nothing";
}

TEST(Create, AcceptsTheLargestCapacities) {
  auto options = valid_options();
  options.max_edges = kMaxCapacity;
  options.max_accounts = kMaxCapacity;
  Graph graph;
  EXPECT_EQ(create(options, graph), TG_OK);
}

TEST(Create, RejectsNullOptions) { expect_create_refused(nullptr, TG_INVALID_ARGUMENT); }

TEST(Create, RejectsNullOutput) {
  const auto options = valid_options();
  EXPECT_EQ(tg_graph_create(&options, nullptr, nullptr), TG_INVALID_ARGUMENT);
}

TEST(Create, UnknownStructVersionIsAVersionMismatch) {
  auto options = valid_options();
  options.struct_version = 2;
  expect_create_refused(&options, TG_VERSION_MISMATCH);
}

TEST(Create, WrongStructSizeIsInvalid) {
  for (const std::uint32_t size : {0u, 31u, 33u}) {
    auto options = valid_options();
    options.struct_size = size;
    expect_create_refused(&options, TG_INVALID_ARGUMENT);
  }
}

TEST(Create, EveryCapacityMustBeAboveZero) {
  auto options = valid_options();
  options.max_edges = 0;
  expect_create_refused(&options, TG_INVALID_ARGUMENT);
  options = valid_options();
  options.max_accounts = 0;
  expect_create_refused(&options, TG_INVALID_ARGUMENT);
  options = valid_options();
  options.memory_budget_bytes = 0;
  expect_create_refused(&options, TG_INVALID_ARGUMENT);
}

TEST(Create, CapacitiesStopAtTwoToThe32MinusTwo) {
  auto options = valid_options();
  options.max_edges = kMaxCapacity + 1;
  expect_create_refused(&options, TG_INVALID_ARGUMENT);
  options = valid_options();
  options.max_accounts = kMaxCapacity + 1;
  expect_create_refused(&options, TG_INVALID_ARGUMENT);
}

TEST(Create, BudgetTooSmallForAnEmptyGraphIsALimit) {
  auto options = valid_options();
  options.memory_budget_bytes = 1;
  expect_create_refused(&options, TG_LIMIT_EXCEEDED);
}

TEST(Create, AllocationFailureIsAStatusAndNoException) {
  const auto options = valid_options();
  tg_graph* out = reinterpret_cast<tg_graph*>(0x1);
  tg_error error = fresh_error();
  fail_next_allocation = true;
  const tg_status status = tg_graph_create(&options, &out, &error);
  const bool allocated = !fail_next_allocation;
  fail_next_allocation = false;

  ASSERT_TRUE(allocated) << "the library did not allocate through the replaced operator";
  EXPECT_EQ(status, TG_OUT_OF_MEMORY);
  EXPECT_EQ(out, nullptr);
  EXPECT_EQ(error.code, TG_OUT_OF_MEMORY);
}

TEST(Error, UnusableErrorStructRefusesTheCallAndIsNotWritten) {
  const auto options = valid_options();
  tg_error error = fresh_error();
  error.struct_version = 2;
  tg_graph* out = reinterpret_cast<tg_graph*>(0x1);
  EXPECT_EQ(tg_graph_create(&options, &out, &error), TG_VERSION_MISMATCH);
  EXPECT_EQ(out, nullptr);
  EXPECT_EQ(error.code, 0);
  EXPECT_EQ(error.message[0], '\0');

  error = fresh_error();
  error.struct_size = 8;
  EXPECT_EQ(tg_graph_create(&options, &out, &error), TG_INVALID_ARGUMENT);
  EXPECT_EQ(error.code, 0);
}

TEST(Stats, EmptyGraphHoldsNothingAndOverwritesEveryField) {
  Graph graph;
  ASSERT_EQ(create(valid_options(), graph), TG_OK);
  tg_stats stats = garbage_stats();
  ASSERT_EQ(tg_graph_stats(graph.get(), &stats, nullptr), TG_OK);
  EXPECT_EQ(stats.struct_size, sizeof stats);
  EXPECT_EQ(stats.struct_version, 1u);
  EXPECT_EQ(stats.edge_count, 0u);
  EXPECT_EQ(stats.account_count, 0u);
  EXPECT_EQ(stats.interval_count, 0u);
  EXPECT_GT(stats.memory_bytes, 0u);
  EXPECT_LE(stats.memory_bytes, valid_options().memory_budget_bytes);
  EXPECT_EQ(stats.poisoned, 0u);
  EXPECT_EQ(stats.reserved0, 0u);
}

TEST(Stats, RefusalsLeaveTheOutputAlone) {
  Graph graph;
  ASSERT_EQ(create(valid_options(), graph), TG_OK);
  tg_error error = fresh_error();

  EXPECT_EQ(tg_graph_stats(graph.get(), nullptr, &error), TG_INVALID_ARGUMENT);

  tg_stats stats = garbage_stats();
  EXPECT_EQ(tg_graph_stats(nullptr, &stats, &error), TG_INVALID_ARGUMENT);

  stats.struct_version = 2;
  EXPECT_EQ(tg_graph_stats(graph.get(), &stats, &error), TG_VERSION_MISMATCH);

  stats.struct_version = 1;
  stats.struct_size = 40;
  EXPECT_EQ(tg_graph_stats(graph.get(), &stats, &error), TG_INVALID_ARGUMENT);
  EXPECT_EQ(stats.edge_count, 0xABABABABABABABABull);
}

TEST(Stats, ReadsMayRunTogether) {
  Graph graph;
  ASSERT_EQ(create(valid_options(), graph), TG_OK);
  std::vector<std::thread> threads;
  std::vector<int> failures(8, 0);
  for (std::size_t t = 0; t < failures.size(); ++t) {
    threads.emplace_back([&graph, &failures, t] {
      for (int i = 0; i < 1000; ++i) {
        tg_stats stats = garbage_stats();
        if (tg_graph_stats(graph.get(), &stats, nullptr) != TG_OK || stats.edge_count != 0) ++failures[t];
      }
    });
  }
  for (auto& thread : threads) thread.join();
  EXPECT_EQ(failures, std::vector<int>(8, 0));
}

TEST(Destroy, NullDoesNothing) { tg_graph_destroy(nullptr); }

}  // namespace
