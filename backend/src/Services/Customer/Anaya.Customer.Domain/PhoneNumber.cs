using Anaya.Shared.Kernel;

namespace Anaya.Customer.Domain;

/// <summary>
/// Slice 10 Part A — D-3 FROZEN by Babi (2026-12-20): PHONE-FIRST identity.
/// The normalised mobile number is the customer identity key, unique per
/// tenant. Normalisation strips spaces/dashes/parentheses/dots and a
/// leading +91 / 91 / 0 prefix, yielding the 10-digit Indian national
/// number by default. Country code and national length are configurable
/// (CustomerIdentity options in Application); validation is fail-closed —
/// anything that does not reduce to exactly the national length of digits
/// (for IN, starting 6–9) is rejected, never guessed or truncated.
/// </summary>
public static class PhoneNumber
{
    public const string DefaultCountryCode = "91";
    public const int DefaultNationalLength = 10;

    public static Result<string> Normalize(string? raw,
        string countryCode = DefaultCountryCode,
        int nationalLength = DefaultNationalLength)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return Result<string>.Failure(Errors.Validation(
                "Phone (mobile number) is required: it is the customer identity key (D-3)."));
        }

        var cc = string.IsNullOrWhiteSpace(countryCode)
            ? DefaultCountryCode
            : countryCode.Trim().TrimStart('+');
        if (nationalLength <= 0)
        {
            nationalLength = DefaultNationalLength;
        }

        var trimmed = raw.Trim();
        var hasPlus = trimmed.StartsWith('+');
        var digits = new string(trimmed.Where(char.IsDigit).ToArray());
        // Any other letters/symbols make it invalid, not strippable noise.
        if (trimmed.Any(c => char.IsLetter(c)))
        {
            return Invalid(raw);
        }

        if (digits.StartsWith("00", StringComparison.Ordinal) && digits.Length > nationalLength)
        {
            digits = digits[2..];
            hasPlus = true;
        }

        if (hasPlus || digits.Length == nationalLength + cc.Length)
        {
            if (!digits.StartsWith(cc, StringComparison.Ordinal))
            {
                return Invalid(raw);
            }

            digits = digits[cc.Length..];
        }
        else if (digits.Length == nationalLength + 1
                 && digits.StartsWith('0'))
        {
            digits = digits[1..];
        }

        if (digits.Length != nationalLength)
        {
            return Invalid(raw);
        }

        // Indian mobiles start 6-9; other configured countries only reject
        // a leading zero (trunk prefix that failed to strip).
        if (cc == DefaultCountryCode && digits[0] is < '6' or > '9')
        {
            return Invalid(raw);
        }

        if (digits[0] == '0')
        {
            return Invalid(raw);
        }

        return Result<string>.Success(digits);
    }

    /// <summary>Masked form for display/logs: ******3210.</summary>
    public static string Mask(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone) || phone.Length <= 4)
        {
            return "****";
        }

        return new string('*', phone.Length - 4) + phone[^4..];
    }

    private static Result<string> Invalid(string raw) =>
        Result<string>.Failure(Errors.Validation(
            $"'{raw}' is not a valid mobile number."));
}
