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

    /// <summary>
    /// The HIS_Procedure.CategoryID codes of surgical procedures, such as ["07"]. Empty: a category whose description has "surg" or
    /// "operat" in it (see SurgicalProcedures).
    /// </summary>
    public string[] SurgicalProcedureCategories { get; set; } = [];
}
