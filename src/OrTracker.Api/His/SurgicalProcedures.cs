using System.Text.RegularExpressions;

namespace OrTracker.Api.His;

/// <summary>
/// Which of a reservation's procedures (INP_OTProcedureMapping) the app shows: the surgical ones only, not the other items booked with
/// the surgery. A procedure is surgical when its category is one of His:SurgicalProcedureCategories (HIS_Procedure.CategoryID), or, when
/// that list is empty, when its category description (HIS_ProcedureCategory) has "surg" or "operat" in it.
/// A reservation none of whose procedures is surgical by that rule shows them all, so a hospital whose categories are named otherwise
/// still sees its procedures (and can then set the list).
/// </summary>
public static partial class SurgicalProcedures
{
    [GeneratedRegex("^[0-9A-Za-z]{1,2}$")]
    private static partial Regex CategoryCode();

    /// <summary>SQL condition: procedure <paramref name="p"/> with category <paramref name="c"/> is surgical.</summary>
    public static string IsSurgical(HisOptions o, string p, string c)
    {
        var codes = o.SurgicalProcedureCategories.Select(x => x.Trim()).Where(x => CategoryCode().IsMatch(x)).Distinct().ToList();
        return codes.Count > 0
            ? $"{p}.CategoryID IN ({string.Join(", ", codes.Select(x => $"'{x}'"))})"
            : $"({c}.CategoryDescription LIKE '%surg%' OR {c}.CategoryDescription LIKE '%operat%')";
    }

    /// <summary>
    /// SQL condition on mapping line <paramref name="m"/> (procedure <paramref name="p"/>, category <paramref name="c"/>) of the reservation
    /// <paramref name="reservation"/>: show it.
    /// </summary>
    public static string Show(HisOptions o, string m, string p, string c, string reservation) => $"""
        ({IsSurgical(o, p, c)} OR NOT EXISTS (
            SELECT 1 FROM dbo.INP_OTProcedureMapping sm WITH (NOLOCK)
            JOIN dbo.HIS_Procedure sp WITH (NOLOCK) ON sp.SetupID = sm.SetupID AND sp.ProjectID = sm.ProjectID AND sp.ProcedureID = sm.ProcedureID
            LEFT JOIN dbo.HIS_ProcedureCategory sc WITH (NOLOCK) ON sc.SetupID = sp.SetupID AND sc.ProjectID = sp.ProjectID AND sc.CategoryID = sp.CategoryID
            WHERE sm.SetupID = {m}.SetupID AND sm.ProjectID = {m}.ProjectID AND sm.OTReservationID = {reservation} AND ISNULL(sm.IsActive, 1) = 1
              AND {IsSurgical(o, "sp", "sc")}))
        """;

    /// <summary>
    /// SQL expression: the surgical procedures of <paramref name="reservation"/>, one "code - name" a line in booking order
    /// (the format of the HIS function it replaces).
    /// </summary>
    public static string Lines(HisOptions o, string reservation) => $"""
        STUFF((SELECT CHAR(10) + pm.ProcedureID + ' - ' + ISNULL(pp.ProcedureName, '')
               FROM dbo.INP_OTProcedureMapping pm WITH (NOLOCK)
               LEFT JOIN dbo.HIS_Procedure pp WITH (NOLOCK) ON pp.SetupID = pm.SetupID AND pp.ProjectID = pm.ProjectID AND pp.ProcedureID = pm.ProcedureID
               LEFT JOIN dbo.HIS_ProcedureCategory pc WITH (NOLOCK) ON pc.SetupID = pp.SetupID AND pc.ProjectID = pp.ProjectID AND pc.CategoryID = pp.CategoryID
               WHERE pm.SetupID = @SetupId AND pm.ProjectID = @ProjectId AND pm.OTReservationID = {reservation} AND ISNULL(pm.IsActive, 1) = 1
                 AND {Show(o, "pm", "pp", "pc", reservation)}
               ORDER BY pm.LineItemNo
               FOR XML PATH(''), TYPE).value('.', 'varchar(max)'), 1, 1, '')
        """;
}
