using Xunit;

// WPF resource loading (Application.LoadComponent) is not safe across parallel STA tests, and the gallery tests need the screen to themselves:
// one collection for the whole assembly runs the tests one after another.
[assembly: CollectionBehavior(CollectionBehavior.CollectionPerAssembly)]
