using Xunit;

// The app under test relies on process-wide state (VariableManager, PhidgetDevice open/attach counters,
// config.yaml in the current directory), so tests run one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
