namespace OrTracker.Api.His;

/// <summary>
/// Which insurance approvals (HIS_ApprovalMain) belong to a surgery. HIS links an approval to the surgery request
/// (HIS_ApprovalMain.AdmissionRequestNo) on some hospitals, but on others to the admission only: the admission names its approval
/// (INP_Admission.ApprovalNo, as HIS's own admission reports join it), or the approval names the admission (HIS_ApprovalMain.AdmissionNo).
/// Any of the three counts; the latest one is the surgery's approval.
/// </summary>
public static class ApprovalLink
{
    /// <summary>
    /// SQL true when the approval <paramref name="am"/> belongs to the surgery of the request <paramref name="requestNo"/> and the admission
    /// whose number and approval number are <paramref name="admissionNo"/> and <paramref name="admissionApprovalNo"/> (SQL expressions,
    /// NULL or 0 when there is none). The approval's SetupID and ProjectID are matched by the caller.
    /// </summary>
    public static string Sql(string am, string requestNo, string admissionNo, string admissionApprovalNo) => $"""
        (({am}.AdmissionRequestNo = {requestNo} AND {requestNo} > 0)
                       OR ({am}.ApprovalNo = {admissionApprovalNo} AND {admissionApprovalNo} > 0)
                       OR ({am}.AdmissionNo = {admissionNo} AND {admissionNo} > 0))
        """;
}
