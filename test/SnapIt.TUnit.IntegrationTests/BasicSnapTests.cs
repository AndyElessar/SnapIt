namespace SnapIt.TUnit.IntegrationTests;

public class BasicSnapTests
{
    [Test]
    public Task NoParameters() => Snap("hello snapshot");

    [Test]
    public Task CalledInsideLambda()
    {
        Func<Task> act = () => Snap("from lambda");
        return act();
    }

    public class Nested
    {
        [Test]
        public Task Inner() => Snap("nested class");
    }
}
