namespace Hexta.PushCampaigns.Campaigns;

/// <summary>An Indian state or union territory by its GST state code.</summary>
/// <param name="Code">The two-digit GST state code, for example "33".</param>
/// <param name="Name">The name, for example "Tamil Nadu".</param>
/// <param name="IsCurrent">False for codes no longer issued (25 and 28), kept so old data still has a name.</param>
public sealed record IndianState(string Code, string Name, bool IsCurrent = true);

/// <summary>
/// Indian states and union territories by GST state code (01–38), the built-in option set "IndianStates".
/// </summary>
public static class IndianStates
{
    /// <summary>Every code from 01 to 38, in code order.</summary>
    public static IReadOnlyList<IndianState> All { get; } =
    [
        new("01", "Jammu and Kashmir"),
        new("02", "Himachal Pradesh"),
        new("03", "Punjab"),
        new("04", "Chandigarh"),
        new("05", "Uttarakhand"),
        new("06", "Haryana"),
        new("07", "Delhi"),
        new("08", "Rajasthan"),
        new("09", "Uttar Pradesh"),
        new("10", "Bihar"),
        new("11", "Sikkim"),
        new("12", "Arunachal Pradesh"),
        new("13", "Nagaland"),
        new("14", "Manipur"),
        new("15", "Mizoram"),
        new("16", "Tripura"),
        new("17", "Meghalaya"),
        new("18", "Assam"),
        new("19", "West Bengal"),
        new("20", "Jharkhand"),
        new("21", "Odisha"),
        new("22", "Chhattisgarh"),
        new("23", "Madhya Pradesh"),
        new("24", "Gujarat"),
        new("25", "Daman and Diu (before 2020; now 26)", IsCurrent: false),
        new("26", "Dadra and Nagar Haveli and Daman and Diu"),
        new("27", "Maharashtra"),
        new("28", "Andhra Pradesh (before 2014; now 37)", IsCurrent: false),
        new("29", "Karnataka"),
        new("30", "Goa"),
        new("31", "Lakshadweep"),
        new("32", "Kerala"),
        new("33", "Tamil Nadu"),
        new("34", "Puducherry"),
        new("35", "Andaman and Nicobar Islands"),
        new("36", "Telangana"),
        new("37", "Andhra Pradesh"),
        new("38", "Ladakh"),
    ];

    /// <summary>The states still issued, as editor options (value = code).</summary>
    public static IReadOnlyList<PushOption> Options { get; } =
        [.. All.Where(x => x.IsCurrent).Select(x => new PushOption(x.Code, x.Name))];

    /// <summary>A state by code, or null.</summary>
    /// <param name="code">The two-digit code.</param>
    /// <returns>The state, or null.</returns>
    public static IndianState? Find(string? code) => All.FirstOrDefault(x => x.Code == code);
}
