namespace OrTracker.Api.His;

/// <summary>
/// The standard OR time of a reservation: the sum of the needed times of its surgical procedures (the ones the app shows, by
/// <see cref="SurgicalProcedures"/>), as HIS's own fn_HIS_GetProcedureSpecialityNeedTime gives each: the surgeon's speciality's time for the
/// procedure (HIS_DoctorSpecialityProcedureMapping.ProcedureNeededTime) when set, else the procedure's (HIS_Procedure.ProcedureTime).
/// Read as minutes (HIS does not say: to confirm with the HIS team). A procedure without a time adds nothing; null when none has one.
/// </summary>
public static class ProcedureStandardTime
{
    /// <summary>
    /// SQL expression (int, minutes, or null) for reservation <paramref name="reservation"/> with primary surgeon <paramref name="surgeon"/>
    /// (both SQL expressions). Parameters: @SetupId, @ProjectId.
    /// </summary>
    public static string Minutes(HisOptions o, string reservation, string surgeon) => $"""
        (SELECT NULLIF(SUM(CAST(ISNULL(dbo.fn_HIS_GetProcedureSpecialityNeedTime(@SetupId, @ProjectId, nm.ProcedureID, ISNULL(nsp.SpecialityID, 0)), 0) AS int)), 0)
         FROM dbo.INP_OTProcedureMapping nm WITH (NOLOCK)
         -- The surgeon's speciality, in an APPLY: SQL Server sums no expression that holds a subquery.
         OUTER APPLY (SELECT TOP 1 ds.SpecialityID FROM dbo.HIS_DoctorSpeciality ds WITH (NOLOCK)
                      WHERE ds.SetupID = @SetupId AND ds.ProjectID = @ProjectId AND ds.DoctorID = {surgeon} AND ds.IsActive = 1
                      ORDER BY ds.SpecialityID) nsp
         LEFT JOIN dbo.HIS_Procedure np WITH (NOLOCK) ON np.SetupID = nm.SetupID AND np.ProjectID = nm.ProjectID AND np.ProcedureID = nm.ProcedureID
         LEFT JOIN dbo.HIS_ProcedureCategory nc WITH (NOLOCK) ON nc.SetupID = np.SetupID AND nc.ProjectID = np.ProjectID AND nc.CategoryID = np.CategoryID
         WHERE nm.SetupID = @SetupId AND nm.ProjectID = @ProjectId AND nm.OTReservationID = {reservation} AND ISNULL(nm.IsActive, 1) = 1
           -- Aliases apart from Show's own (sm, sp, sc), so its subquery still refers to this line.
           AND {SurgicalProcedures.Show(o, "nm", "np", "nc", reservation)})
        """;

    /// <summary>
    /// Minutes over the standard: how much <paramref name="minutes"/> passes <paramref name="standard"/>, when it passes it by more than
    /// <paramref name="tolerance"/>; else null (within it, or either unknown).
    /// </summary>
    public static int? Over(int? minutes, int? standard, int tolerance) =>
        minutes is { } m && standard is { } s && s > 0 && m - s > Math.Max(0, tolerance) ? m - s : null;
}
