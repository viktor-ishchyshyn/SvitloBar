using Xunit;

// Prevent parallel test execution from racing on global static UI theme/language state (ThemeManager / UiStrings).
[assembly: CollectionBehavior(DisableTestParallelization = true)]
