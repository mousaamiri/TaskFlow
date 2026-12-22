namespace TaskFlow.Application.Common;

/// <summary>Parses API enum names strictly: names only, never numeric ordinals, and the value must be defined.</summary>
internal static class EnumParsing
{
    internal static bool TryParseDefined<TEnum>(string? raw, out TEnum value)
        where TEnum : struct, Enum
    {
        value = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (char.IsDigit(trimmed[0]) || trimmed[0] is '-' or '+')
        {
            return false;
        }

        foreach (var name in Enum.GetNames<TEnum>())
        {
            if (string.Equals(name, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                value = Enum.Parse<TEnum>(name);
                return true;
            }
        }

        return false;
    }
}
