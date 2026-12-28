using System.Runtime.CompilerServices;

// Lets Moq proxy interfaces over the internal types generated for the test-only [SoftDelete] sample.
[assembly: InternalsVisibleTo("DynamicProxyGenAssembly2")]
