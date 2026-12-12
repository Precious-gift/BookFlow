using System.Globalization;
using System.Net.Mail;
using System.Text.RegularExpressions;
using BookFlow.Application.Exceptions;
using BookFlow.Application.Models.PublicBooking;
using BookFlow.Domain.Services;

namespace BookFlow.Application.Validation;

public static class BookingValidation
{
    // Same ISO region set offered by the approved T-31 selector; independent of host locale data.
    private static readonly HashSet<string> Regions = ("AD AE AF AG AI AL AM AO AQ AR AS AT AU AW AX AZ BA BB BD BE BF BG BH BI BJ BL BM BN BO BQ BR BS BT BV BW BY BZ CA CC CD CF CG CH CI CK CL CM CN CO CR CU CV CW CX CY CZ DE DJ DK DM DO DZ EC EE EG EH ER ES ET FI FJ FK FM FO FR GA GB GD GE GF GG GH GI GL GM GN GP GQ GR GS GT GU GW GY HK HM HN HR HT HU ID IE IL IM IN IO IQ IR IS IT JE JM JO JP KE KG KH KI KM KN KP KR KW KY KZ LA LB LC LI LK LR LS LT LU LV LY MA MC MD ME MF MG MH MK ML MM MN MO MP MQ MR MS MT MU MV MW MX MY MZ NA NC NE NF NG NI NL NO NP NR NU NZ OM PA PE PF PG PH PK PL PM PN PR PS PT PW PY QA RE RO RS RU RW SA SB SC SD SE SG SH SI SJ SK SL SM SN SO SR SS ST SV SX SY SZ TC TD TF TG TH TJ TK TL TM TN TO TR TT TV TW TZ UA UG UM US UY UZ VA VC VE VG VI VN VU WF WS YE YT ZA ZM ZW")
        .Split(' ').ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static DateTime Validate(CreateBookingRequest request, PhoneNormalizationService normalizer)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.ServiceId == Guid.Empty) errors["serviceId"] = ["Service is required."];
        // Require the UTC designator, seconds, and at most SQL datetime2's seven fractional digits.
        string[] formats = ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'"];
        if (!DateTime.TryParseExact(request.StartTimeUtc, formats, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var start))
            errors["startTimeUtc"] = ["Supply a UTC timestamp with seconds and a Z suffix."];
        else if (!Regex.IsMatch(request.StartTimeUtc!, @"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?Z\z", RegexOptions.CultureInvariant))
            errors["startTimeUtc"] = ["Supply a UTC timestamp with seconds and a Z suffix."];
        if (string.IsNullOrWhiteSpace(request.CustomerName) || request.CustomerName.Length > 100)
            errors["customerName"] = ["Name is required and must not exceed 100 characters."];
        var email = request.CustomerEmail?.Trim();
        if (!string.IsNullOrEmpty(email) && (request.CustomerEmail!.Length > 256 ||
                !MailAddress.TryCreate(email, out var address) || address.Address != email))
            errors["customerEmail"] = ["Supply a valid email of at most 256 characters."];
        if (request.CustomerPhoneRegion is not null && (request.CustomerPhoneRegion.Length != 2 ||
                !Regions.Contains(request.CustomerPhoneRegion)))
            errors["customerPhoneRegion"] = ["Supply an ISO 3166-1 alpha-2 region or omit it."];
        try { normalizer.Normalize(request.CustomerPhone!, request.CustomerPhoneRegion); }
        catch (ArgumentException) { errors["customerPhone"] = ["Supply a phone with a 1 to 50 character normalized identity and no extension."]; }
        if (errors.Count != 0) throw new ValidationException(errors);
        return start;
    }
}
