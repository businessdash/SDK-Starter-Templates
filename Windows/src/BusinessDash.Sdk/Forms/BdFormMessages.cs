namespace BusinessDash.Forms;

/// <summary>
/// What a visitor reads under a field. One function so every element says the
/// same thing for the same problem; an app rewords or localizes by giving the
/// controller its own <see cref="BdFormController.Messages"/>.
/// </summary>
public static class BdFormMessages
{
    public static string Message(string reason, string label, BdFormField? field)
    {
        var name = label.Length > 0 ? label : "This field";
        switch (reason)
        {
            case "required":
                return field?.Type switch
                {
                    "boolean" when field.MustBeTrue == true => "Please confirm to continue.",
                    "or_condition" => "Fill in at least one side to continue.",
                    "multi_populator" => "Add at least one entry.",
                    _ => $"{name} is required.",
                };
            case "business_email": return "Please use your work email address.";
            case "regex": return $"{name} isn't in the expected format.";
            case "options": return "Choose one of the listed options.";
            case "unknown_field": return $"{name} isn't part of this form.";
            case "range_order": return "The end must come after the start.";
            case "range_same_day": return "Choose an end date after the start date.";
            case "type": return $"{name} has an invalid value.";
            case "format":
                return field?.Type switch
                {
                    "email" => "Enter a valid email address.",
                    "phone" => "Enter a valid phone number.",
                    "url" or "image_input" => "Enter a valid web address, like example.com.",
                    "address" => "Enter a 5-digit ZIP code.",
                    "month_year" => "Choose a month and a year.",
                    "color_picker" => "Enter a hex color, like #3366FF.",
                    "schedule" => "Choose a valid time.",
                    "number" or "measurement" => "Enter a whole number.",
                    "currency" when field.CurrencyConfig?.AllowDecimal == false => "Enter a whole amount.",
                    "currency" => "Enter an amount of 0 or more.",
                    _ => $"{name} isn't valid.",
                };
            case "min": return $"Enter {BdJS.String(field?.Validation?.Min ?? field?.SliderConfig?.Min ?? 0)} or more.";
            case "max":
                if ((field?.Validation?.Max ?? field?.SliderConfig?.Max) is { } max) return $"Enter {BdJS.String(max)} or less.";
                if (field?.Type == "star_rating") return $"Choose up to {field.StarRatingConfig?.MaxStars ?? 5} stars.";
                if (field?.Type != "file_upload") return $"{name} is too long.";
                var files = field.FileConfig?.MaxFiles ?? 1;
                return $"Attach at most {files} file{(files == 1 ? "" : "s")}.";
            default:
                // A repeater reports its child: "Age: max".
                var colon = reason.IndexOf(':');
                return colon < 0
                    ? $"{name} isn't valid."
                    : $"{reason[..colon]}: {Message(reason[(colon + 1)..].Trim(), "", null).ToLowerInvariant()}";
        }
    }
}
