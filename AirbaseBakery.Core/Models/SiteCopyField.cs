using System.Collections.Frozen;
using System.ComponentModel.DataAnnotations;
using System.Reflection;

namespace AirbaseBakery.Core.Models;

/// <summary>Built-in text customers see while the owner has left the field blank.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class DefaultTextAttribute(string text) : Attribute
{
    public string Text { get; } = text;
}

/// <summary>
/// One piece of owner-editable text. Every <see cref="SiteCopy"/> property with a <see cref="DisplayAttribute"/>
/// is a field, and its attributes are the only place its label, length limit, and default are declared.
/// </summary>
public sealed class SiteCopyField
{
    private readonly PropertyInfo property;

    private SiteCopyField(PropertyInfo property)
    {
        this.property = property;
        Label = property.GetCustomAttribute<DisplayAttribute>()?.GetName() ?? property.Name;
        MaxLength = property.GetCustomAttribute<StringLengthAttribute>()?.MaximumLength
                    ?? throw new InvalidOperationException($"SiteCopy.{property.Name} needs a [StringLength].");
        IsRequired = property.IsDefined(typeof(RequiredAttribute));
        IsMultiline = property.GetCustomAttribute<DataTypeAttribute>()?.DataType == DataType.MultilineText;
        DefaultText = property.GetCustomAttribute<DefaultTextAttribute>()?.Text;
    }

    public static FrozenDictionary<string, SiteCopyField> All { get; } = typeof(SiteCopy).GetProperties()
        .Where(p => p.IsDefined(typeof(DisplayAttribute)))
        .Select(p => new SiteCopyField(p))
        .ToFrozenDictionary(f => f.Key);

    public string Key => property.Name;
    public string Label { get; }
    public int MaxLength { get; }
    public bool IsRequired { get; }
    public bool IsMultiline { get; }
    public string? DefaultText { get; }

    public string? Get(SiteCopy copy) => (string?)property.GetValue(copy);

    /// <summary>Saves trimmed text; blank clears the field so the default (or nothing) shows.</summary>
    public void Set(SiteCopy copy, string? value) => property.SetValue(copy, Clean(value));

    /// <summary>The text a customer sees for a stored value.</summary>
    public string Display(string? value) => Clean(value) ?? DefaultText ?? string.Empty;

    /// <summary>Checks a new value against the property's validation attributes; null when it is valid.</summary>
    public string? Validate(string? value)
    {
        var errors = new List<ValidationResult>();
        var context = new ValidationContext(new SiteCopy()) { MemberName = Key, DisplayName = Label };
        return Validator.TryValidateProperty(Clean(value), context, errors) ? null : errors[0].ErrorMessage;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
