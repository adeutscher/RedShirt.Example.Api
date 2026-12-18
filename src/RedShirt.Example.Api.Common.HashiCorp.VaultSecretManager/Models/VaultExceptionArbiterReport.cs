namespace RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Models;

internal sealed class VaultExceptionArbiterReport
{
    public required bool AlreadyHandled { get; init; }
    public required bool IsExpected { get; init; }
    public required bool CouldBeExternallySolvable { get; init; }
    public required bool CouldBeTransient { get; init; }
}
