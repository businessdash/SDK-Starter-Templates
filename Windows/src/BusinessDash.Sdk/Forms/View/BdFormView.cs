namespace BusinessDash.Forms;

/// <summary>One choice as a control lists it.</summary>
internal sealed record BdOption(string Value, string Label, string? Image = null, string? Icon = null, string? Detail = null)
{
    internal static IReadOnlyList<BdOption> Of(BdFormField field) =>
        (field.Options ?? []).Select(option => new BdOption(option, option, Icon: field.OptionIcons?.GetValueOrDefault(option))).ToList();

    /// <summary>What a search in the list finds.</summary>
    internal static IReadOnlyList<BdOption> Search(IReadOnlyList<BdOption> options, string query)
    {
        var wanted = BdJS.Trim(query);
        bool Has(string text) => text.Contains(wanted, StringComparison.CurrentCultureIgnoreCase);
        return wanted.Length == 0 ? options : options.Where(option => Has(option.Label) || Has(option.Value)).ToList();
    }

    /// <summary>A list with one item put in, or taken out.</summary>
    internal static IReadOnlyList<string> Toggle(IReadOnlyList<string> picked, string item) =>
        picked.Contains(item) ? picked.Where(other => other != item).ToList() : [.. picked, item];
}

/// <summary>What the keyboard on a touch screen should offer.</summary>
internal enum BdInputKind
{
    Text,
    Name,
    Email,
    Phone,
    Url,
    Number,
}

/// <summary>What a form's view decides before it draws anything.</summary>
internal static class BdFormView
{
    /// <summary>The input for a field's autofill token (HTML <c>autocomplete</c> vocabulary).</summary>
    internal static BdInputKind InputKind(string? token) => token switch
    {
        "email" => BdInputKind.Email,
        "tel" or "tel-national" => BdInputKind.Phone,
        "url" => BdInputKind.Url,
        "one-time-code" => BdInputKind.Number,
        "name" or "given-name" or "additional-name" or "family-name" or "nickname" => BdInputKind.Name,
        _ => BdInputKind.Text,
    };

    /// <summary>The first field with an error, in the order the visitor sees them.</summary>
    internal static string? FirstErrorKey(BdFormController form)
    {
        IEnumerable<string> Walk(IReadOnlyList<BdFormField> nodes, IReadOnlyList<BdFieldPath.Entry> entries)
        {
            foreach (var node in nodes)
            {
                var path = new BdFieldPath(node.Id, entries);
                yield return path.Key;
                var children = node.Children ?? [];
                var scopes = node.Type == "multi_populator"
                    ? Enumerable.Range(0, Math.Max(form.Entries(path).Count, 1)).Select(path.In)
                    : [entries];
                foreach (var key in scopes.SelectMany(scope => Walk(children, scope))) yield return key;
            }
        }

        return Walk(form.VisibleFields, []).FirstOrDefault(form.State.Errors.ContainsKey);
    }

    /// <summary>What a failed submit says above the buttons.</summary>
    internal static string? FailureText(BdFormState state, BdFormStrings strings) =>
        state is { IsSubmitting: false, Result: BdSubmitFailure failure }
            ? failure.Reason is BdSubmitFailureReason.ClientValidationFailed or BdSubmitFailureReason.ValidationFailed && state.Errors.Count > 0
                ? strings.ErrorNotice
                : failure.Message
            : null;

    /// <summary>The coupon the form gives, on its last step.</summary>
    internal static (string Notice, string? FinePrint)? Coupon(BdFormController form, BdFormStrings strings)
    {
        if (!form.IsLastStep) return null;
        var coupon = form.State.Schema?.Actions.FirstOrDefault(action => !string.IsNullOrEmpty(action.Coupon?.Code))?.Coupon;
        return coupon is null
            ? null
            : (coupon.Notice?.Replace("{code}", coupon.Code, StringComparison.Ordinal) ?? string.Format(null, strings.CouponApplied, coupon.Code),
                coupon.FinePrint);
    }

    internal static bool ShowsProgress(BdFormController form) =>
        form.IsConsecutive && form.Settings.ShowProgress != false && form.StepCount > 1;

    /// <summary>
    /// The heading over one side of an either/or question, or null where the
    /// field in it already says the same.
    /// </summary>
    internal static string? SideLabel(BdFormField node, int index, BdFormStrings strings)
    {
        var child = node.Children![index];
        var named = index switch
        {
            0 => node.OrConditionConfig?.LeftLabel,
            1 => node.OrConditionConfig?.RightLabel,
            _ => null,
        };
        var side = !string.IsNullOrEmpty(named) ? named
            : child.Label.Length > 0 ? child.Label
            : string.Format(null, strings.OptionLetter, BdQuizArrange.ChoiceLetter(index));
        var labelsItself = !BdFieldType.IsContainer(child.Type) && child.Type != "multi_populator" && !BdFieldType.HasNoLabel(child.Type);
        return labelsItself && side == child.Label ? null : side;
    }

    internal static string ItemLabel(BdFormField repeater, BdFormStrings strings) =>
        repeater.PopulatorConfig?.ItemLabel is { Length: > 0 } item ? item
        : repeater.Label.Length > 0 ? repeater.Label : strings.Entry;

    internal static bool MarkedRequired(BdFormField field) =>
        (field.Required || field.MustBeTrue == true) && !BdFieldType.IsStaticOrLayout(field.Type);

    /// <summary>A measurement as BD keeps it: the number, its unit, and the same in the base unit.</summary>
    internal static BdJson Measurement(double? number, string unit, BdUnitCategory category)
    {
        var parts = new List<(string, BdJson)> { ("unit", unit), ("baseUnit", category.BaseUnit) };
        if (number is not { } n)
        {
            parts.Add(("value", ""));
        }
        else
        {
            parts.Add(("value", n));
            if (BdUnits.ConvertToBase(n, unit, category) is { } inBase) parts.Add(("base", inBase));
        }

        return BdJson.Object(parts);
    }

    /// <summary>What a deposit costs, as the card field says it: <c>25.00 USD</c>.</summary>
    internal static string? DepositText(BdPaymentConfig? config) => config is { Mode: "deposit", AmountCents: { } cents }
        ? $"{BdJS.ToFixed(cents / 100.0, 2)} {BdJS.Upper(config.Currency ?? "usd")}"
        : null;
}
