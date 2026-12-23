using Xunit.Sdk;

// The login roles belong to the server, not to one test database, so tests that set their passwords
// must not run beside each other.
[assembly: Xunit.v3.Parallelization(Mode = ParallelMode.None)]
