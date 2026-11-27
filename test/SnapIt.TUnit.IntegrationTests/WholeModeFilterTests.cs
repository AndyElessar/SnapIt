namespace SnapIt.TUnit.IntegrationTests;

public class WholeModeFilterTests
{
    private const string Html = """
        <html>
        <head><title>generated at 2026-11-26 10:00</title></head>
        <body>
          <p>stable content</p>
        </body>
        </html>
        """;

    [Test]
    public Task OnlyTheBody() => Snap(Html).From("<body>").To("</body>");

    [Test]
    public Task FromIndexAndMarker() =>
        Snap(Html)
            .FromIndex(s => s.LastIndexOf("<p>"))
            .To("</p>");
}
