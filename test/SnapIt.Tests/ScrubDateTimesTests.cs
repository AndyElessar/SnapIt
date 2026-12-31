using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SnapIt.Internal;

namespace SnapIt.Tests;

public record Stamp(string Text, DateTimeOffset At, DateTime Utc);

[JsonSerializable(typeof(Stamp))]
public partial class StampContext : JsonSerializerContext;

/// <summary>ScrubDateTimes and Replacement.DateTimes: numbered placeholders for ISO 8601 date-times (design.md §6.3).</summary>
public class ScrubDateTimesTests
{
    private const string A = "2026-12-31T18:48:11Z";
    private const string B = "2027-01-01T02:48:11.877+08:00";

    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method");

    private async Task<string> Received(Func<Task> snap)
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(snap);
        return File.ReadAllText(Directory.GetFiles(_dir, "*.received.*").Single());   // .txt, or .json after SnapJson
    }

    [Test]
    public async Task DateTimes_AreNumberedInOrderOfFirstAppearance_AndTheSameTextKeepsItsNumber()
    {
        string received = await Received(() => SnapFactory.Create($"x {A} y {B} z {A}", Target).ScrubDateTimes());

        await Assert.That(received).IsEqualTo("x DateTime_1 y DateTime_2 z DateTime_1");
    }

    [Test]
    public async Task TheSameInstant_KeepsItsNumber_InEveryForm()
    {
        // If the text were compared, the numbers would depend on the time zone of the machine,
        // and on the last digit of the fraction ("O" keeps a zero there, System.Text.Json drops it)
        string received = await Received(() => SnapFactory.Create(
            "2026-12-31T18:48:11Z 2026-12-31T18:48:11.000Z 2026-12-31T18:48:11+00:00 2027-01-01T02:48:11+08:00 2026-12-31T13:18:11-0530 2026-12-31T18:48:12Z",
            Target).ScrubDateTimes());

        await Assert.That(received).IsEqualTo("DateTime_1 DateTime_1 DateTime_1 DateTime_1 DateTime_1 DateTime_2");
    }

    [Test]
    public async Task WithoutAnOffset_TheTextDecides()
    {
        // No offset means no instant, so such a value is never equal to one with an offset
        string received = await Received(() => SnapFactory.Create(
            "2026-12-31T18:48:11 2026-12-31T18:48:11.0000000 2026-12-31T18:48:11Z 2026-12-31T18:48:11.5", Target).ScrubDateTimes());

        await Assert.That(received).IsEqualTo("DateTime_1 DateTime_1 DateTime_2 DateTime_3");
    }

    [Test]
    public async Task Fractions_AreComparedAsDigits_AlsoBeyondATick()
    {
        string received = await Received(() => SnapFactory.Create(
            "2026-12-31T18:48:11.87Z 2026-12-31T18:48:11.8700000Z 2026-12-31T18:48:11.870000001Z", Target).ScrubDateTimes());

        await Assert.That(received).IsEqualTo("DateTime_1 DateTime_1 DateTime_2");
    }

    [Test]
    public async Task FieldsOutOfRange_AreStillReplaced_ByTheirText()
    {
        string received = await Received(() => SnapFactory.Create(
            "9999-99-99T99:99:99Z 9999-99-99T99:99:99Z 9999-99-99T99:99:99+00:00 0001-01-01T00:00:00+14:00", Target).ScrubDateTimes());

        await Assert.That(received).IsEqualTo("DateTime_1 DateTime_1 DateTime_2 DateTime_3");
    }

    [Test]
    [Arguments("2026-12-31T18:48:11")]                  // No offset
    [Arguments("2026-12-31T18:48:11Z")]
    [Arguments("2026-12-31T18:48:11.8771234Z")]         // The 7 digits of .NET
    [Arguments("2026-12-31T18:48:11.877123456Z")]       // Nanoseconds from another system
    [Arguments("2026-12-31T18:48:11+08:00")]
    [Arguments("2026-12-31T18:48:11.877-05:30")]
    [Arguments("2026-12-31T18:48:11+0800")]             // Offset without a colon
    [Arguments(@"2026-12-31T18:48:11.877\u002B08:00")]  // The plus sign, escaped inside a JSON string
    public async Task Iso8601DateTimes_AreReplaced(string value)
    {
        string received = await Received(() => SnapFactory.Create($"\"at\": \"{value}\", id_{value}.", Target).ScrubDateTimes());

        await Assert.That(received).IsEqualTo("\"at\": \"DateTime_1\", id_DateTime_1.");
    }

    [Test]
    [Arguments("2026-12-31")]                           // Only a date: often stable data, such as a birthday
    [Arguments("18:48:11")]                             // Only a time
    [Arguments("2026-12-31 18:48:11")]                  // A space, not T
    [Arguments("2026-12-31T18:48")]                     // No seconds
    [Arguments("31/12/2026 18:48:11")]                  // A culture format
    [Arguments("12026-12-31T18:48:11")]                 // Part of a longer run of letters and digits
    [Arguments("v2026-12-31T18:48:11")]
    [Arguments("2026-12-31T18:48:110")]
    [Arguments("2026-12-31T18:48:11Zulu")]
    [Arguments("2026-12-31T18:48:11.5Zulu")]            // Never a part of the value: the fraction would stay
    [Arguments("2026-12-31T18:48:11.877z")]
    [Arguments("2026-12-31T18:48:11.877UTC")]
    public async Task OtherForms_AreNotReplaced(string content)
    {
        string received = await Received(() => SnapFactory.Create(content, Target).ScrubDateTimes());

        await Assert.That(received).IsEqualTo(content);
    }

    [Test]
    [Arguments("2026-12-31T18:48:11,200,OK", "DateTime_1,200,OK")]                                    // A comma is not a fraction: 200 can be the next field
    [Arguments("2026-12-31T18:48:11,2026-12-31T18:49:02,OK", "DateTime_1,DateTime_2,OK")]
    [Arguments("2026-12-31T18:48:11-2027-01-01T00:00:00", "DateTime_1-DateTime_2")]                   // -2027 is not an offset
    [Arguments("2026-12-31T18:48:11.5+2027-01-01T00:00:00.5", "DateTime_1+DateTime_2")]
    [Arguments("2026-12-31T18:48:11-2027-01-01", "DateTime_1-2027-01-01")]                            // Also before a date without a time
    [Arguments("2026-12-31T18:48:11Z/2026-12-31T18:48:11Z", "DateTime_1/DateTime_1")]
    public async Task ValuesNextToOtherFields_AreReplacedOneByOne(string content, string expected)
    {
        string received = await Received(() => SnapFactory.Create(content, Target).ScrubDateTimes());

        await Assert.That(received).IsEqualTo(expected);
    }

    [Test]
    public async Task WhatSystemTextJsonWrites_IsReplaced()
    {
        DateTime now = DateTime.Now;
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream))
        {
            writer.WriteStartArray();
            writer.WriteStringValue(now);                                              // Local: has the offset of the machine
            writer.WriteStringValue(now.ToUniversalTime());                            // Utc: ends with Z
            writer.WriteStringValue(DateTime.SpecifyKind(now, DateTimeKind.Unspecified));
            writer.WriteStringValue(new DateTimeOffset(now));
            writer.WriteStringValue(new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc)); // No fraction
            writer.WriteEndArray();
        }

        string json = Encoding.UTF8.GetString(stream.ToArray());
        string received = await Received(() => SnapFactory.Create(json, Target).ScrubDateTimes().Replace(Numbers(), "N"));

        await Assert.That(received).IsEqualTo("[\"DateTime_N\",\"DateTime_N\",\"DateTime_N\",\"DateTime_N\",\"DateTime_N\"]");
    }

    // The values above can be equal as text (for example when the machine runs in UTC), so the numbers are not fixed
    private static System.Text.RegularExpressions.Regex Numbers() => new("(?<=DateTime_)[0-9]+");

    [Test]
    public async Task SnapJson_WithTheDefaultEncoderOfTheContext_IsReplaced()
    {
        // The default encoder escapes the plus sign of a string. SortKeys writes every value as a string.
        DateTimeOffset at = new(2026, 12, 31, 18, 48, 11, TimeSpan.FromHours(8));
        Stamp stamp = new(at.ToString("O"), at, at.UtcDateTime);
        StampContext context = new(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Default });

        string received = await Received(() => SnapFactory.CreateJson(stamp, context.Stamp, SnapJsonOptions.SortKeys, Target).ScrubDateTimes());

        await Assert.That(received).IsEqualTo("""
            {
              "At": "DateTime_1",
              "Text": "DateTime_1",
              "Utc": "DateTime_1"
            }
            """.ReplaceLineEndings("\n"));
    }

    [Test]
    public async Task EveryMode_GivesTheSameResult_AndLinesShareTheNumbers()
    {
        string content = $"x {A}\r\ny {B}\r\nz {A}";

        string whole = await Received(() => SnapFactory.Create(content, Target).ScrubDateTimes());
        string lines = await Received(() => SnapFactory.Create(content, Target).Split().ScrubDateTimes());
        string asyncWhole = await Received(() => SnapFactory.Create(new StringReader(content), Target).ScrubDateTimes());
        string asyncLines = await Received(() => SnapFactory.Create(new StringReader(content), Target).Split().ScrubDateTimes());
        string replacement = await Received(() => SnapFactory.Create(content, Target).Replace(Replacement.DateTimes));
        string replacementLines = await Received(() => SnapFactory.Create(content, Target).Split().Replace(Replacement.DateTimes));

        await Assert.That(whole).IsEqualTo("x DateTime_1\ny DateTime_2\nz DateTime_1");
        // Line mode ends every line with \n, also the last one (design.md §6.2)
        await Assert.That(lines).IsEqualTo(whole + "\n");
        await Assert.That(asyncWhole).IsEqualTo(whole);
        await Assert.That(asyncLines).IsEqualTo(whole + "\n");
        await Assert.That(replacement).IsEqualTo(whole);
        await Assert.That(replacementLines).IsEqualTo(whole + "\n");
    }

    [Test]
    public async Task Numbering_StartsAgainForEachRun_AlsoForTheSharedReplacement()
    {
        // If the numbers were kept, the second snapshot of each pair would get DateTime_2
        string wholeFirst = await Received(() => SnapFactory.Create(A, Target).Replace(Replacement.DateTimes));
        string wholeSecond = await Received(() => SnapFactory.Create(B, Target).Replace(Replacement.DateTimes));
        string linesFirst = await Received(() => SnapFactory.Create(A, Target).Split().Replace(Replacement.DateTimes));
        string linesSecond = await Received(() => SnapFactory.Create(B, Target).Split().Replace(Replacement.DateTimes));

        await Assert.That([wholeFirst, wholeSecond, linesFirst, linesSecond]).IsEquivalentTo(["DateTime_1", "DateTime_1", "DateTime_1\n", "DateTime_1\n"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task GuidsAndDateTimes_AreNumberedSeparately()
    {
        string received = await Received(() => SnapFactory.Create($"3f2a8c1e-0000-4000-8000-00000000000a {A} {B}", Target)
            .Replace(Replacement.Guids, Replacement.DateTimes));

        await Assert.That(received).IsEqualTo("Guid_1 DateTime_1 DateTime_2");
    }
}
