using BusinessDash.Forms;

namespace BusinessDash.Sdk.Tests.Forms;

public class FormControllerTests
{
    private static async Task<BdFormController> Loaded(IBdFormsBackend backend)
    {
        var form = new BdFormController("contact", backend);
        await form.LoadAsync();
        return form;
    }

    private static Task<BdFormController> Loaded(string fields) => Loaded(new MockFormsBackend(fields));

    [Fact]
    public async Task LoadsAndSubmitsWithOutputKeys()
    {
        var backend = new MockFormsBackend("""
            [{"id":"f1","type":"text","label":"Your name","required":true,"key":"full_name"},
             {"id":"f2","type":"email","label":"Email","required":true},
             {"id":"t","type":"title","label":"Hello"}]
            """);
        var form = await Loaded(backend);
        Assert.Equal(BdLoadStatus.Ready, form.State.Status);
        form.SetValue("f1", "Ada");
        form.SetValue("f2", "ada@example.com");
        BdSubmitSuccess? heard = null;
        form.Succeeded += (_, success) => heard = success;
        Assert.True((await form.SubmitAsync())!.IsSuccess);
        Assert.True(form.IsSubmitted);
        Assert.Equal("sub_1", heard?.SubmissionId);
        Assert.Equal("Ada", backend.LastData["full_name"].StringValue);
        Assert.Equal("ada@example.com", backend.LastData["f2"].StringValue);
        Assert.False(backend.LastData.ContainsKey("t"));
        Assert.Equal("windows-app", backend.Submissions[0].Source);
    }

    [Fact]
    public async Task RequiredAndFormatErrorsBlockSubmit()
    {
        var backend = new MockFormsBackend(
            """[{"id":"name","type":"text","label":"Name","required":true},{"id":"email","type":"email","label":"Email"}]""");
        var form = await Loaded(backend);
        form.SetValue("email", "not-an-email");
        var failure = Assert.IsType<BdSubmitFailure>(await form.SubmitAsync());
        Assert.Equal(BdSubmitFailureReason.ClientValidationFailed, failure.Reason);
        Assert.Equal("Name is required.", form.Error("name"));
        Assert.Equal("Enter a valid email address.", form.Error("email"));
        Assert.Empty(backend.Submissions);
        Assert.Equal(1, form.State.ErrorAttempts);
    }

    [Fact]
    public async Task LeavingAFieldShowsFormatButNotRequiredUntilAttempted()
    {
        var form = await Loaded("""[{"id":"email","type":"email","label":"Email","required":true}]""");
        form.Validate("email");
        Assert.Null(form.Error("email"));
        form.SetValue("email", "bad");
        form.Validate("email");
        Assert.Equal("Enter a valid email address.", form.Error("email"));
        form.SetValue("email", "good@example.com");
        Assert.Null(form.Error("email"));
    }

    [Fact]
    public async Task BusinessEmailRule()
    {
        var form = await Loaded("""[{"id":"email","type":"email","label":"Work email","emailConfig":{"businessOnly":true}}]""");
        form.SetValue("email", "someone@gmail.com");
        form.Validate("email");
        Assert.Equal("Please use your work email address.", form.Error("email"));
    }

    [Fact]
    public async Task SteppedFormValidatesEachStepAndFollowsConditions()
    {
        var form = await Loaded(new MockFormsBackend(
            """
            [{"id":"kind","type":"radio","label":"Kind","required":true,"options":["Home","Business"]},
             {"id":"biz","type":"condition_block","label":"",
              "conditionRule":{"fieldId":"kind","operator":"eq","value":"Business"},
              "children":[{"id":"company","type":"text","label":"Company","required":true}]},
             {"id":"notes","type":"textarea","label":"Notes"}]
            """,
            """{"isConsecutive":true}"""));
        Assert.Equal(2, form.StepCount); // the business page is hidden until chosen
        Assert.False(form.Next());
        Assert.Equal("Kind is required.", form.Error("kind"));
        form.SetValue("kind", "Business");
        Assert.Equal(3, form.StepCount);
        Assert.True(form.Next());
        Assert.Equal(1, form.CurrentStep);
        Assert.False(form.Next());
        Assert.Equal("Company is required.", form.Error("company"));
        form.Back();
        Assert.Empty(form.State.Errors);
        form.SetValue("kind", "Home");
        Assert.Equal(2, form.StepCount);
        Assert.True((await form.SubmitAsync())!.IsSuccess); // a hidden required field doesn't block
    }

    [Fact]
    public async Task ASubmitGoesToTheStepWithTheFirstError()
    {
        var form = await Loaded(new MockFormsBackend(
            """
            [{"id":"a","type":"text","label":"A"},
             {"id":"page","type":"input_group","label":"","children":[{"id":"b","type":"text","label":"B","required":true}]},
             {"id":"c","type":"text","label":"C"}]
            """,
            """{"isConsecutive":true}"""));
        await form.SubmitAsync();
        Assert.Equal(1, form.CurrentStep);
        Assert.Equal("B is required.", form.Error("b"));
    }

    [Fact]
    public async Task RepeaterErrorsLandOnTheEntryField()
    {
        var backend = new MockFormsBackend("""
            [{"id":"kids","type":"multi_populator","label":"Children","populatorConfig":{"maxInstances":3},
              "children":[{"id":"kname","type":"text","label":"Name","required":true},
                          {"id":"kage","type":"number","label":"Age","validation":{"min":0,"max":17}}]}]
            """);
        var form = await Loaded(backend);
        BdFieldPath kids = "kids";
        form.SetValue(new BdFieldPath("kname", kids.In(0)), "Sam");
        form.AddEntry(kids);
        form.SetValue(new BdFieldPath("kage", kids.In(1)), 30);
        await form.SubmitAsync();
        Assert.Equal("Name is required.", form.Error(new BdFieldPath("kname", kids.In(1))));
        Assert.Equal("Enter 17 or less.", form.State.Errors["kids[1].kage"]);
        form.RemoveEntry(kids, 1);
        Assert.Single(form.Entries(kids));
        Assert.True((await form.SubmitAsync())!.IsSuccess);
        Assert.Equal(BdJson.Parse("""[{"kname":"Sam"}]"""), backend.LastData["kids"]);
    }

    [Fact]
    public async Task CalculationsRecomputeOnEdit()
    {
        var form = await Loaded("""
            [{"id":"qty","type":"number","label":"Qty"},{"id":"price","type":"currency","label":"Price"},
             {"id":"total","type":"calculation","label":"Total",
              "calculationConfig":{"formula":"q * p","inputMap":[{"variable":"q","fieldId":"qty"},{"variable":"p","fieldId":"price"}]}}]
            """);
        form.SetValue("qty", 3);
        form.SetValue("price", 2.5);
        Assert.Equal(7.5, form.Value("total")?.DoubleValue);
        form.SetValue("qty", null);
        Assert.Equal(BdJson.Null, form.Value("total")); // a missing input leaves the result empty
    }

    [Fact]
    public async Task FilesUploadOnSubmitAndSwapPlaceholders()
    {
        var backend = new MockFormsBackend("""
            [{"id":"docs","type":"file_upload","label":"Docs","fileConfig":{"maxFiles":2,"allowedTypes":["application/pdf"]}},
             {"id":"pic","type":"image_input","label":"Photo"}]
            """);
        var form = await Loaded(backend);
        form.AddFiles("docs", [new BdPickedFile(new byte[10], "a.pdf", "application/pdf"), new BdPickedFile(new byte[10], "b.png", "image/png")]);
        Assert.Single(form.Value("docs")!.ArrayValue!);
        Assert.Equal("File type not allowed: image/png", form.Error("docs"));
        form.SetImage("pic", new BdPickedFile([255], "me.heic", "image/heic"));
        Assert.True(BdFormRules.IsPendingUpload(form.Value("pic")));
        Assert.True((await form.SubmitAsync())!.IsSuccess);
        Assert.Equal(["a.pdf", "me.heic"], backend.Uploads.Order());
        Assert.Equal("https://cdn.example.com/a.pdf", backend.LastData["docs"].ArrayValue![0]["url"]?.StringValue);
        Assert.Equal("https://cdn.example.com/me.heic", backend.LastData["pic"].StringValue);
    }

    [Fact]
    public async Task FailedUploadKeepsTheFormOpen()
    {
        var backend = new MockFormsBackend("""[{"id":"docs","type":"file_upload","label":"Docs"}]""") { FailUploads = true };
        var form = await Loaded(backend);
        form.AddFiles("docs", [new BdPickedFile([1], "x.txt", "text/plain")]);
        var failure = Assert.IsType<BdSubmitFailure>(await form.SubmitAsync());
        Assert.Equal(BdSubmitFailureReason.NetworkError, failure.Reason);
        Assert.Equal("Upload failed.", form.Error("docs"));
        Assert.Empty(backend.Submissions);
        Assert.True(BdFormRules.IsPendingUpload(form.Value("docs")!.ArrayValue![0])); // still there to retry
        Assert.False(form.State.IsSubmitting);
        Assert.Equal(0, form.State.UploadingCount);
    }

    [Fact]
    public async Task AFormTakesFiveFilesInAll()
    {
        var form = await Loaded("""
            [{"id":"a","type":"file_upload","label":"A","fileConfig":{"maxFiles":5}},
             {"id":"b","type":"file_upload","label":"B","fileConfig":{"maxFiles":5}}]
            """);
        BdPickedFile[] three = [.. Enumerable.Range(0, 3).Select(i => new BdPickedFile([1], $"{i}.txt", "text/plain"))];
        form.AddFiles("a", three);
        form.AddFiles("b", three);
        await form.SubmitAsync();
        Assert.Equal("At most 5 files in total.", form.Error("a"));
        Assert.Equal("At most 5 files in total.", form.Error("b"));
    }

    [Fact]
    public async Task ServerIssuesMapBackToFields()
    {
        var form = await Loaded(new MockFormsBackend("""[{"id":"f1","type":"text","label":"Code","key":"promo"}]""")
        {
            Answer = (422, """{"error":"validation_failed","message":"Bad","issues":[{"id":"promo","label":"Code","reason":"regex"}]}"""),
        });
        form.SetValue("f1", "x");
        var failure = Assert.IsType<BdSubmitFailure>(await form.SubmitAsync());
        Assert.Equal(BdSubmitFailureReason.ValidationFailed, failure.Reason);
        Assert.Equal("Code isn't in the expected format.", form.Error("f1"));
    }

    [Theory]
    [InlineData(401, "{}", BdSubmitFailureReason.Unauthorized)]
    [InlineData(403, "{}", BdSubmitFailureReason.Forbidden)]
    [InlineData(402, "{}", BdSubmitFailureReason.PlanRequired)]
    [InlineData(402, """{"reason":"payment_required"}""", BdSubmitFailureReason.PaymentRequired)]
    [InlineData(402, """{"reason":"service_suspended"}""", BdSubmitFailureReason.ServiceSuspended)]
    [InlineData(429, "{}", BdSubmitFailureReason.RateLimited)]
    [InlineData(404, "{}", BdSubmitFailureReason.NotFound)]
    [InlineData(400, "{}", BdSubmitFailureReason.InvalidRequest)]
    [InlineData(400, """{"error":"validation_failed"}""", BdSubmitFailureReason.ValidationFailed)]
    [InlineData(500, "{}", BdSubmitFailureReason.ServerError)]
    public void StatusCodesMapLikeTheJsSdk(int status, string body, BdSubmitFailureReason reason) =>
        Assert.Equal(reason, BdPackageFormsBackend.Failure(status, BdJson.Parse(body)).Reason);

    [Fact]
    public async Task CollectionMatchConditions()
    {
        var form = await Loaded("""
            [{"id":"plan","type":"collection_select","label":"Plan"},
             {"id":"vip","type":"condition_block","label":"",
              "conditionRule":{"fieldId":"plan","operator":"eq","value":"premium","matchField":"tier"},
              "children":[{"id":"concierge","type":"text","label":"Concierge","required":true}]}]
            """);
        // The records a condition compares load by themselves.
        Assert.Equal(2, form.State.CollectionOptions["plan"].Items.Count);
        form.SetValue("plan", "r2");
        Assert.False(form.IsVisible(form.Field("vip")!));
        form.SetValue("plan", "r1");
        Assert.True(form.IsVisible(form.Field("vip")!));
        Assert.False((await form.SubmitAsync())!.IsSuccess);
        Assert.NotNull(form.Error("concierge"));
    }

    [Fact]
    public async Task PaymentHandlerStoresTheIntent()
    {
        var form = await Loaded("""[{"id":"card","type":"credit_card","label":"Card","required":true}]""");
        await form.CollectPaymentAsync("card");
        Assert.Equal("Card entry isn't set up in this app.", form.Error("card"));
        form.PaymentHandler = (intent, _, _) => Task.FromResult(intent.IntentId);
        await form.CollectPaymentAsync("card");
        Assert.Equal("seti_1", form.Value("card")?.StringValue);
        Assert.Null(form.Error("card"));
    }

    [Fact]
    public async Task DateRangeOrder()
    {
        var form = await Loaded("""[{"id":"trip","type":"date_range","label":"Trip"}]""");
        form.SetValue("trip", BdJson.Object(("start", "2026-12-10"), ("end", "2026-12-01")));
        form.Validate("trip");
        Assert.Equal("The end must come after the start.", form.Error("trip"));
    }

    [Fact]
    public async Task CustomMessages()
    {
        var form = await Loaded("""[{"id":"n","type":"text","label":"Nom","required":true}]""");
        form.Messages = (reason, label, _) => reason == "required" ? $"{label} est obligatoire." : reason;
        await form.SubmitAsync();
        Assert.Equal("Nom est obligatoire.", form.Error("n"));
    }

    [Fact]
    public async Task ResetRestoresTheStartingValues()
    {
        var form = await Loaded("""[{"id":"n","type":"text","label":"N","defaultValue":"hi"}]""");
        Assert.False(form.IsDirty);
        form.SetValue("n", "changed");
        Assert.True(form.IsDirty);
        form.Reset();
        Assert.Equal("hi", form.Value("n")?.StringValue);
        Assert.False(form.IsDirty);
    }

    [Fact]
    public async Task ScheduleSlotsLoad()
    {
        var form = await Loaded("""[{"id":"when","type":"schedule","label":"When","scheduleConfig":{"mode":"auto"}}]""");
        await form.LoadScheduleSlotsAsync("when");
        Assert.Equal(3, form.State.ScheduleSlots["when"].Items.Count);
    }

    [Fact]
    public async Task LoadFailureIsAStateNotAThrow()
    {
        var form = await Loaded(new MockFormsBackend("[]") { Missing = true });
        Assert.Equal(BdLoadStatus.Failed, form.State.Status);
        Assert.Equal("Form not found.", form.State.LoadError);
    }

    [Fact]
    public async Task AFormInTheAppSubmitsWithoutAServer()
    {
        var schema = BdFormSchema.FromJson("""{"id":"d","slug":"demo","fields":[{"id":"n","type":"text","label":"N","required":true}]}""");
        var form = new BdFormController(schema, new BdLocalFormsBackend(schema));
        Assert.IsType<BdSubmitFailure>(await form.SubmitAsync());
        form.SetValue("n", "Ada");
        var success = Assert.IsType<BdSubmitSuccess>(await form.SubmitAsync());
        Assert.True(success.DryRun);
        Assert.StartsWith("demo-", success.SubmissionId);
    }
}
