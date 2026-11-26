namespace SnapIt.TUnit.IntegrationTests;

public class ParameterizedSnapTests
{
    [Test]
    [Arguments("value1")]
    [Arguments("value2")]
    public Task OneParameter(string p1) => Snap($"input: {p1}");

    [Test]
    [Arguments(1, null)]
    [Arguments(2.5, "a/b")]
    public Task MixedValues(double number, string? text) => Snap($"{number} {text}");

    [Test]
    [Arguments("x")]
    public Task WithCancellationToken(string p1, CancellationToken cancellationToken) => Snap($"input: {p1}");
}
