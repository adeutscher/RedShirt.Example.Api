namespace RedShirt.Example.Api.Interop.UnitTests.Tests;

/// <summary>
///     Guards the NSwag target in the interop project. Client.generated.cs is written during the build, and a build
///     that does not compile it still succeeds, with an interop assembly that holds only the hand-written types.
/// </summary>
public class GeneratedClientTests
{
    [Fact]
    public void InteropAssembly_HasGeneratedClients()
    {
        var clients = typeof(EventStreamListener).Assembly.GetExportedTypes()
            .Where(type => type.IsInterface && type.Name.StartsWith('I') && type.Name.EndsWith("Client"))
            .Where(type => typeof(EventStreamListener).Assembly.GetExportedTypes()
                .Any(implementation => implementation.IsClass && type.IsAssignableFrom(implementation)))
            .ToList();

        Assert.NotEmpty(clients);
    }
}
