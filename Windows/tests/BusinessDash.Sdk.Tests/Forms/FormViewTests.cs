using System.Globalization;
using BusinessDash.SignIn;
using BusinessDash.Forms;

namespace BusinessDash.Sdk.Tests.Forms;

/// <summary>The controls' own logic: what they write, how they fit, and how stored HTML reads back.</summary>
public class FormViewTests
{
    // When columns stack.

    [Theory]
    [InlineData(320, 1)]
    [InlineData(411, 1)]
    [InlineData(412, 2)] // 200 + 12 + 200
    [InlineData(640, 2)]
    [InlineData(3840, 2)]
    [InlineData(0, 1)]
    [InlineData(double.PositiveInfinity, 2)] // not laid out yet, or inside a scroller
    public void TwoColumnsStackWhenTheyDontFit(double width, int columns) => Assert.Equal(columns, BdColumns.Fit(width, 2, 200, 12));

    [Fact]
    public void BiggerTextStacksSooner()
    {
        Assert.Equal(2, BdColumns.Fit(500, 2, 200, 12));
        Assert.Equal(1, BdColumns.Fit(500, 2, 200, 12, textScale: 1.5));
        // Smaller text doesn't squeeze in more.
        Assert.Equal(1, BdColumns.Fit(400, 2, 200, 12, textScale: 0.5));
        Assert.Equal(1, BdColumns.Fit(500, 0, 200, 12));
    }

    [Theory]
    [InlineData(1000, 4, 4)]
    [InlineData(330, 4, 2)] // three fit; two and two reads better than three and one
    [InlineData(330, 5, 3)]
    [InlineData(330, 7, 2)] // three would leave one alone
    [InlineData(90, 4, 1)]
    public void RowsComeOutEven(double width, int cells, int columns) => Assert.Equal(columns, BdColumns.Even(width, cells, 100, 10));

    private static BdRichLine Line(string text, BdLineKind kind = BdLineKind.Paragraph) => new(kind, [new BdTextRun(text)]);

    // Rich text: the editor's lines and the HTML BD keeps.

    [Fact]
    public void ParagraphsAndInlineFormattingBecomeBdHtml() => Assert.Equal(
        "<p>Hello <strong>bold</strong> and <em>soft</em> and <s>gone</s></p><p>Second</p>",
        BdRichText.Html(
        [
            new BdRichLine(BdLineKind.Paragraph,
            [
                // An editor splits a run wherever it likes.
                new BdTextRun("Hel"), new BdTextRun("lo "), new BdTextRun("bold", Bold: true), new BdTextRun(" and "),
                new BdTextRun("soft", Italic: true), new BdTextRun(" and "), new BdTextRun("gone", Strike: true),
            ]),
            Line("Second"),
        ]));

    [Fact]
    public void ListsGroupConsecutiveItems() => Assert.Equal(
        "<p>Intro</p><ul><li>one</li><li>two</li></ul><ol><li>first</li><li>second</li></ol>",
        BdRichText.Html(
        [
            Line("Intro"), Line("one", BdLineKind.Bullet), Line("two", BdLineKind.Bullet),
            Line("first", BdLineKind.Numbered), Line("second", BdLineKind.Numbered),
        ]));

    [Fact]
    public void BlankLinesSurviveButTrailingOnesDont()
    {
        Assert.Equal("<p>a</p><p><br></p><p>b</p>", BdRichText.Html([Line("a"), Line(""), Line("b"), Line(""), Line(" ")]));
        Assert.Equal("", BdRichText.Html([Line("  "), Line("")]));
        Assert.Equal("", BdRichText.Html([Line(" ", BdLineKind.Bullet)]));
        Assert.Equal("", BdRichText.Html([]));
    }

    [Fact]
    public void TypedMarkupIsEscapedNotInjected() => Assert.Equal(
        "<p>&lt;script&gt;x&lt;/script&gt; &amp; 2*3*4</p>", BdRichText.Html([Line("<script>x</script> & 2*3*4")]));

    [Theory]
    [InlineData("<p>Hello <strong>bold</strong> <em>soft</em></p><p><br></p><ul><li>one</li><li>two</li></ul><ol><li>a</li></ol>")]
    [InlineData("<p><strong><em><s>all</s></em></strong> &lt;b&gt; &amp;</p>")]
    [InlineData("<ul><li>one</li></ul><p>between</p><ul><li><strong>two</strong> more</li></ul>")]
    [InlineData("<p>a</p><p><br></p><p><br></p><p>b</p>")]
    public void StoredHtmlRoundTripsThroughTheEditor(string html) => Assert.Equal(html, BdRichText.Html(BdRichText.Lines(html)));

    [Fact]
    public void HtmlFromOtherEditorsBecomesLines()
    {
        Assert.Equal("<ul><li>one</li><li>two</li></ul>", BdRichText.Html(BdRichText.Lines("<ul>\n <li><p>one</p></li>\n <li><p>two</p></li>\n</ul>")));
        Assert.Equal("<p>a</p><p>b</p>", BdRichText.Html(BdRichText.Lines("a<br>b")));
        Assert.Equal("<p>Big</p><p>text</p>", BdRichText.Html(BdRichText.Lines("<h2>Big</h2><blockquote>text</blockquote>")));
        Assert.Empty(BdRichText.Lines(""));
    }

    // Reading richtext content.

    private static string Text(string html) => string.Concat(BdHtml.Runs(html).Select(run => run.Text));

    [Fact]
    public void HtmlReadsAsStyledTextWithSafeLinksOnly()
    {
        const string html = "<p>Hi <strong>there</strong> &amp; <a href=\"https://bd.test\">visit</a> <a href=\"javascript:alert(1)\">bad</a></p><ul><li>one</li><li>two</li></ul>";
        Assert.Equal("Hi there & visit bad\n\n• one\n• two", Text(html));
        var link = Assert.Single(BdHtml.Runs(html), run => run.Link is not null);
        Assert.Equal(("visit", "https://bd.test"), (link.Text, link.Link));
        Assert.Contains(BdHtml.Runs(html), run => run is { Text: "there", Bold: true });
    }

    [Theory]
    [InlineData("a < b", "a < b")]
    [InlineData("<h1>Big</h1><p>one</p>\n<p>two</p><br>", "Big\n\none\n\ntwo")]
    [InlineData("<ol><li>a<ul><li>b</li></ul></li><li>c</li></ol>after", "1. a\n    • b\n2. c\n\nafter")]
    [InlineData("<!-- note -->x", "x")]
    [InlineData("", "")]
    public void HtmlReadsAsLines(string html, string text) => Assert.Equal(text, Text(html));

    [Fact]
    public void EntitiesDecode()
    {
        Assert.Equal("“Fish” & chips — 5 > 3 ©", BdHtml.DecodeEntities("&ldquo;Fish&rdquo; &amp; chips &mdash; 5 &gt; 3 &#169;"));
        Assert.Equal("&unknown; &#xZZ; &#xD800; 😀", BdHtml.DecodeEntities("&unknown; &#xZZ; &#xD800; &#x1F600;"));
    }

    [Theory]
    [InlineData(" mailto:a@b.co ", "mailto:a@b.co")]
    [InlineData("tel:+15550100", "tel:+15550100")]
    [InlineData("https://bd.test/a?b=c", "https://bd.test/a?b=c")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("file:///C:/Windows/System32/calc.exe", null)]
    [InlineData("ms-settings:privacy", null)]
    [InlineData("C:\\Windows\\notepad.exe", null)]
    [InlineData("not a url", null)]
    public void OnlyWebMailAndPhoneLinksAreSafe(string raw, string? safe) => Assert.Equal(safe, BdHtml.SafeLink(raw));

    // Numbers typed as text.

    [Theory]
    [InlineData("-12.5", true, true, "-12.5")]
    [InlineData("1a2,5.7", true, false, "12.57")] // a comma is a decimal point; a second point is dropped
    [InlineData("1-2.5", false, true, "125")]
    [InlineData("-12", true, false, "12")]
    [InlineData("040", true, true, "40")] // typing after the seeded 0 replaces it
    [InlineData("-007", true, true, "-7")]
    [InlineData("0.5", true, true, "0.5")]
    [InlineData("00", true, true, "0")]
    public void NumericEntryFiltersWhatTheFieldDoesntAllow(string typed, bool allowDecimal, bool allowNegative, string kept) =>
        Assert.Equal(kept, BdNumeric.Sanitize(typed, allowDecimal, allowNegative));

    [Fact]
    public void PartialNumbersStayTyped()
    {
        Assert.All(["", "-", ".", "-."], text => Assert.Null(BdNumeric.Parse(text)));
        Assert.Equal(1, BdNumeric.Parse("1."));
        Assert.Equal(("", "1.5", "3"), (BdNumeric.Format(null), BdNumeric.Format(1.5), BdNumeric.Format(3)));
        Assert.Equal([BdJson.Of(""), BdJson.Of(2.5), BdJson.Of("two")], new[] { "  ", " 2.5 ", "two" }.Select(BdNumeric.QuizAnswer));
    }

    [Fact]
    public void ASliderSnapsToItsSteps()
    {
        var scale = BdSliderScale.Of(new BdSliderConfig(0, 1, 0.1, "percent"));
        Assert.Equal(0.3, scale.Snap(0.32));
        Assert.Equal("0.3%", scale.Text(0.3));
        Assert.True(scale.HasTicks);
        Assert.Equal(15, BdSliderScale.Of(new BdSliderConfig(5, 50, 10)).Snap(16));
        Assert.Equal(50, BdSliderScale.Of(new BdSliderConfig(5, 50, 10)).Snap(50));
        // Nonsense settings still make a slider.
        Assert.Equal(new BdSliderScale(10, 11, 1, null), BdSliderScale.Of(new BdSliderConfig(10, 2, 0)));
        Assert.False(BdSliderScale.Of(null).HasTicks);
    }

    // Colors, dates and times.

    [Fact]
    public void HexColorsParseAndNormalize()
    {
        Assert.Equal(new BdColor(0x33, 0x66, 0x99), BdHex.Parse("#369"));
        Assert.Equal("#3B82F6", BdHex.Text(BdHex.Parse("3b82f6")!.Value));
        Assert.All(["#12345", "#GGGGGG", "", " +1234"], hex => Assert.Null(BdHex.Parse(hex)));
        // The check mark on a picked swatch.
        Assert.Equal(BdColor.White, BdHex.Parse("#1E293B")!.Value.Foreground);
        Assert.NotEqual(BdColor.White, BdHex.Parse("#FACC15")!.Value.Foreground);
    }

    [Fact]
    public void TimesReadAndWriteAsHoursAndMinutes()
    {
        Assert.Equal(new TimeOnly(9, 5), BdDateText.Time("09:05"));
        Assert.Equal(new TimeOnly(23, 59), BdDateText.Time("23:59:30"));
        Assert.All([null, "", "24:00", "9", "09:60", "-1:00"], text => Assert.Null(BdDateText.Time(text)));
        Assert.Equal("07:30", BdDateText.Hhmm(new TimeOnly(7, 30)));
        Assert.Equal("2026-11-20", BdDateText.Ymd(BdDateText.Date("2026-11-20T10:00:00Z")!.Value));
        Assert.All([null, "", "soon", "2026-02-30"], text => Assert.Null(BdDateText.Date(text)));
    }

    [Theory]
    [InlineData("9", "09:00")]
    [InlineData(" 9:30 ", "09:30")]
    [InlineData("2pm", "14:00")]
    [InlineData("2:15 pm", "14:15")]
    [InlineData("14:30", "14:30")]
    [InlineData("25", null)]
    [InlineData("noonish", null)]
    [InlineData("", null)]
    public void ATypedTimeIsRead(string typed, string? hhmm) =>
        Assert.Equal(hhmm, BdDateText.Typed(typed, CultureInfo.GetCultureInfo("en-US")) is { } time ? BdDateText.Hhmm(time) : null);

    [Fact]
    public void ATimePickerOffersTheDayInSteps()
    {
        var half = BdDateText.Times(null);
        Assert.Equal(48, half.Count);
        Assert.Equal(new BdOption("00:00", "12:00 AM"), half[0]);
        Assert.Equal(new BdOption("23:30", "11:30 PM"), half[^1]);
        Assert.Equal(new BdOption("22:30", "22:30"), BdDateText.Times(new BdTimeConfig(Format: "24h", StepMinutes: 90))[^1]);
    }

    [Fact]
    public void MonthAndYearNeedBoth()
    {
        Assert.Equal((2026, 3), BdDateText.MonthYear("2026-03"));
        Assert.Equal((null, null), BdDateText.MonthYear("2026-13"));
        Assert.Equal("", BdDateText.MonthYear(2026, null));
        Assert.Equal("2026-03", BdDateText.MonthYear(2026, 3));
        Assert.Equal((1926, 2036), BdDateText.Years(null, 2026));
        Assert.Equal((2030, 2030), BdDateText.Years(new BdMonthYearConfig(2030, 2020), 2026));
    }

    [Fact]
    public void BookingTimesGroupByTheDayTheVisitorIsIn()
    {
        var chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
        var days = BdDateText.ByDay(["2026-07-02T14:00:00Z", "2026-07-02T03:30:00.000Z", "never", "2026-07-02T15:00:00Z"], chicago);
        Assert.Equal([new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 2)], days.Select(day => day.Day));
        Assert.Equal(("2026-07-02T03:30:00.000Z", new TimeOnly(22, 30)), Assert.Single(days[0].Times));
        Assert.Equal([new TimeOnly(9, 0), new TimeOnly(10, 0)], days[1].Times.Select(time => time.Time));
        Assert.Equal("America/Chicago", BdDateText.ZoneName(chicago));
        Assert.Equal("America/Chicago", BdDateText.ZoneName(TimeZoneInfo.CreateCustomTimeZone("Central Standard Time", TimeSpan.FromHours(-6), "x", "x")));
    }

    // Options, files and icons.

    [Fact]
    public void OptionsSearchAndToggle()
    {
        IReadOnlyList<BdOption> states = [new("CA", "California"), new("TX", "Texas")];
        Assert.Equal("TX", Assert.Single(BdOption.Search(states, " tex ")).Value);
        Assert.Equal("CA", Assert.Single(BdOption.Search(states, "ca")).Value);
        Assert.Equal(2, BdOption.Search(states, " ").Count);
        Assert.Equal(["a", "b"], BdOption.Toggle(["a"], "b"));
        Assert.Equal(["b"], BdOption.Toggle(["a", "b"], "a"));
    }

    [Fact]
    public void TheFileDialogShowsWhatTheFieldTakes()
    {
        Assert.Null(BdFileTypes.Extensions(null));
        Assert.Equal([".pdf", ".docx"], BdFileTypes.Extensions([".PDF", "application/vnd.openxmlformats-officedocument.wordprocessingml.document"])!);
        var images = BdFileTypes.Extensions(["image/*"])!;
        Assert.Contains(".png", images);
        Assert.Contains(".heic", images);
        Assert.DoesNotContain(".mp4", images);
        // A type with no extension we know: show every file.
        Assert.Equal("All files|*.*", BdFileTypes.DialogFilter(["application/x-custom", ".pdf"]));
        Assert.Equal("Accepted files|*.pdf|All files|*.*", BdFileTypes.DialogFilter([".pdf"]));
        Assert.Equal("image/jpeg", BdFileTypes.Mime("Photo.JPG"));
        Assert.Equal("application/octet-stream", BdFileTypes.Mime("README"));
        // What the dialog offers, the rules accept.
        Assert.All(images, extension => Assert.True(BdFormRules.IsFileTypeAllowed("x" + extension, BdFileTypes.Mime("x" + extension), ["image/*"])));
    }

    [Fact]
    public void LucideSvgBecomesPathData()
    {
        const string svg = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="none"><circle cx="12" cy="12" r="10"/><path d="m4.93 4.93 4.24 4.24"/><rect width="5" height="7" x="16" y="14" rx="1"/><line x1="2" x2="22" y1="10" y2="10"/><polygon points="1,2 3,4 5,6"/><circle cx="7.5" cy="7.5" r=".5" fill="currentColor"/><path d="nonsense"/></svg>""";
        var paths = BdSvg.Paths(svg);
        Assert.Equal(
            [
                "M 2 12 A 10 10 0 1 0 22 12 A 10 10 0 1 0 2 12 Z",
                "m 4.93 4.93 4.24 4.24",
                "M 17 14 L 20 14 A 1 1 0 0 1 21 15 L 21 20 A 1 1 0 0 1 20 21 L 17 21 A 1 1 0 0 1 16 20 L 16 15 A 1 1 0 0 1 17 14 Z",
                "M 2 10 L 22 10",
                "M 1 2 3 4 5 6 Z",
                "M 7 7.5 A 0.5 0.5 0 1 0 8 7.5 A 0.5 0.5 0 1 0 7 7.5 Z",
            ],
            paths.Select(path => path.Data));
        Assert.Equal([false, false, false, false, false, true], paths.Select(path => path.Filled));
    }

    [Theory]
    [InlineData("M18.376 2.622a1 1 0 1 1 3.002 3.002L17.36 9.643a.5.5 0 0 0 0 .707z", "M 18.376 2.622 a 1 1 0 1 1 3.002 3.002 L 17.36 9.643 a .5 .5 0 0 0 0 .707 z")]
    [InlineData("M1-2h3a2 2 0 01.5.5", "M 1 -2 h 3 a 2 2 0 0 1 .5 .5")]
    [InlineData("M1 2 3", null)]
    [InlineData("L1 2", null)]
    [InlineData("M1 2X", null)]
    [InlineData("", null)]
    public void PackedPathNumbersAreSpacedOut(string raw, string? data) => Assert.Equal(data, BdSvg.PathData(raw));

    // What a form's view decides.

    [Fact]
    public void AutofillTokensPickTheInput() => Assert.Equal(
        [BdInputKind.Email, BdInputKind.Phone, BdInputKind.Name, BdInputKind.Text],
        new[] { "email", "tel", "given-name", null }.Select(BdFormView.InputKind));

    private static BdFormController Form(string fields, string rest = "")
    {
        var schema = BdFormSchema.FromJson($$"""{"id":"f","slug":"f","fields":{{fields}}{{rest}}}""");
        return new BdFormController(schema, new BdLocalFormsBackend(schema));
    }

    [Theory]
    [InlineData("^(a+)+$")] // linear engine
    [InlineData("^(?=.)(a+)+$")] // needs the other one: gives up quickly, and the answer passes
    public void AnAuthorsPatternNeverFreezesTheForm(string pattern)
    {
        var regex = BdFormRules.CompileFieldRegex(pattern)!;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        BdFormRegex.Test(regex, new string('a', 5000) + "!");
        Assert.True(clock.ElapsedMilliseconds < 1000, $"{clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task TheFirstErrorIsTheOneHighestOnTheScreen()
    {
        var form = Form("""
            [{"id":"kids","type":"multi_populator","label":"Kids","children":[{"id":"name","type":"text","label":"Name"},{"id":"age","type":"text","label":"Age","required":true}]},
             {"id":"email","type":"email","label":"Email","required":true}]
            """);
        Assert.Null(BdFormView.FirstErrorKey(form));
        form.AddEntry("kids");
        form.SetValue(new BdFieldPath("name", new BdFieldPath("kids").In(1)), "Ada");
        await form.SubmitAsync();
        Assert.Equal("kids[1].age", BdFormView.FirstErrorKey(form));
        Assert.Equal(new BdFormStrings().ErrorNotice, BdFormView.FailureText(form.State, new BdFormStrings()));
    }

    [Fact]
    public void AnEitherOrSideIsNamedOnce()
    {
        var node = BdFormField.FromJson("""
            {"id":"or","type":"or_condition","label":"Reach you","orConditionConfig":{"leftLabel":"By email"},
             "children":[{"id":"e","type":"email","label":"Email"},{"id":"p","type":"phone","label":"Phone"},{"id":"g","type":"input_group","label":""}]}
            """);
        var strings = new BdFormStrings();
        Assert.Equal(["By email", null, "Option C"], Enumerable.Range(0, 3).Select(i => BdFormView.SideLabel(node, i, strings)));
    }

    [Fact]
    public void ACouponShowsOnTheLastStep()
    {
        var form = Form(
            """[{"id":"a","type":"text","label":"A"},{"id":"b","type":"text","label":"B"}]""",
            ""","settings":{"isConsecutive":true},"actions":[{"type":"coupon","coupon":{"code":"SAVE10","notice":"You get {code}","finePrint":"Once"}}]""");
        var strings = new BdFormStrings();
        Assert.True(BdFormView.ShowsProgress(form));
        Assert.Null(BdFormView.Coupon(form, strings));
        form.Next();
        Assert.Equal(("You get SAVE10", "Once"), BdFormView.Coupon(form, strings));
    }

    [Fact]
    public void AMeasurementKeepsItsBaseUnit()
    {
        var length = BdUnits.Category("length")!;
        var written = BdFormView.Measurement(2, "km", length);
        Assert.Equal(2, written["value"]?.DoubleValue);
        Assert.Equal(length.BaseUnit, written["baseUnit"]?.StringValue);
        Assert.Equal(BdUnits.ConvertToBase(2, "km", length), written["base"]?.DoubleValue);
        Assert.Equal("", BdFormView.Measurement(null, "km", length)["value"]?.StringValue);
    }

    [Fact]
    public void ADepositSaysItsAmount()
    {
        Assert.Equal("25.00 USD", BdFormView.DepositText(new BdPaymentConfig("deposit", 2500)));
        Assert.Null(BdFormView.DepositText(new BdPaymentConfig("card_on_file", 2500)));
    }

    [Fact]
    public void AFileThatsTooBigIsRefusedBeforeItsRead()
    {
        var form = Form("""[{"id":"cv","type":"file_upload","label":"CV","fileConfig":{"allowedTypes":[".pdf"],"maxSize":1}}]""");
        Assert.Null(form.Refusal("cv", "cv.pdf", "application/pdf", 1000));
        Assert.NotNull(form.Refusal("cv", "cv.pdf", "application/pdf", 2_000_000));
        Assert.Contains("1 MB", form.Error("cv"));
        Assert.NotNull(form.Refusal("cv", "cv.exe", "application/octet-stream", 1));
    }
}
