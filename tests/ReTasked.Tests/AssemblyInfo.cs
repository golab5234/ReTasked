using Xunit;

// Real pipes, processes, UI Automation and hooks: one test at a time, like the platform and UI snapshot tests, so a busy
// build machine cannot starve the pipe and UI Automation callbacks of one test with the blocking waits of another.
[assembly: CollectionBehavior(CollectionBehavior.CollectionPerAssembly)]
