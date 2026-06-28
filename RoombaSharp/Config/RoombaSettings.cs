namespace RoombaSharp.Config;

/// <summary>
/// Configuration for connecting to the iRobot cloud. The email/password are your
/// iRobot Home account credentials and should be supplied via user-secrets or
/// appsettings.Local.json (both gitignored) — never committed.
/// </summary>
public sealed class RoombaSettings
{
    public const string SectionName = "Roomba";

    /// <summary>iRobot Home account email.</summary>
    public string Email { get; set; } = "";

    /// <summary>iRobot Home account password.</summary>
    public string Password { get; set; } = "";

    /// <summary>ISO country code used for endpoint discovery (e.g. "US").</summary>
    public string CountryCode { get; set; } = "US";

    /// <summary>
    /// Optional BLID to select a specific robot when the account has more than one.
    /// Leave empty to use the first robot returned by the account.
    /// </summary>
    public string? Blid { get; set; }

    /// <summary>
    /// iRobot household id (e.g. "irbt.hh.xxxx") for the schedules API. Find it in a
    /// schedule's household_schedule_id, or the app. Optional — routines are skipped if unset.
    /// </summary>
    public string? HouseholdId { get; set; }
}
