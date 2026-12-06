namespace OrTracker.Api.His;

/// <summary>
/// Where HIS is. The connection string is "ConnectionStrings:His"; it should be a read-only login.
/// SetupId and ProjectId pick the organisation and the hospital branch every query is filtered by.
/// </summary>
public sealed class HisOptions
{
    public string SetupId { get; set; } = "";
    public short ProjectId { get; set; }
    public int CommandTimeoutSeconds { get; set; } = 30;
}
