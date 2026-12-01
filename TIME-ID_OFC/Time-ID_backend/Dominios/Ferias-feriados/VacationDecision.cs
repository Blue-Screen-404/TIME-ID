public interface IVacationDecision
{
    VacationStatus Result { get; }
    void Apply(Vacation vacation, IEnumerable<Vacation> existingVacations);
}

public sealed class ApproveVacationDecision : IVacationDecision
{
    public VacationStatus Result => VacationStatus.Approved;

    public void Apply(Vacation vacation, IEnumerable<Vacation> existingVacations)
    {
        ArgumentNullException.ThrowIfNull(vacation);
        vacation.StartReview();
        vacation.Approve(existingVacations);
    }
}

public sealed class RejectVacationDecision : IVacationDecision
{
    public VacationStatus Result => VacationStatus.Rejected;

    public void Apply(Vacation vacation, IEnumerable<Vacation> existingVacations)
    {
        ArgumentNullException.ThrowIfNull(vacation);
        vacation.StartReview();
        vacation.Reject();
    }
}

public static class VacationDecisions
{
    public static IVacationDecision ForStatus(string status) => status switch
    {
        "Aprovada" => new ApproveVacationDecision(),
        "Recusada" => new RejectVacationDecision(),
        _ => throw new ArgumentException("A decisão exige status aprovado ou recusado.", nameof(status))
    };
}
