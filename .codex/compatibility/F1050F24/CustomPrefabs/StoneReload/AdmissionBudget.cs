#nullable enable

namespace Emberglass.CustomPrefabs.StoneReload;
internal readonly record struct EffectUnits(long Admissions, long Contexts, long Releases)
{
    internal static readonly EffectUnits Limit = new(49088, 4096, 64);
    internal bool Nonnegative => Admissions >= 0 && Contexts >= 0 && Releases >= 0;
    internal bool Fits(EffectUnits cap) => Nonnegative && Admissions <= cap.Admissions && Contexts <= cap.Contexts && Releases <= cap.Releases;
    internal static EffectUnits Add(EffectUnits a, EffectUnits b) => new(checked(a.Admissions+b.Admissions), checked(a.Contexts+b.Contexts), checked(a.Releases+b.Releases));
}
internal sealed record OperationCharge(string Operation, EffectUnits Units, int MaximumAttempts);
// A bounded admitted-operation account, not a callback-frequency certificate.
// The sticky rejection path neither throws nor allocates on repeated calls.
internal sealed class AdmissionBudget
{
    readonly object _sync = new();
    readonly OperationCharge[] _charges;
    readonly int[] _attempts;
    readonly EffectUnits _allocation;
    EffectUnits _spent;
    bool _closed;
    internal EffectUnits Spent { get { lock (_sync) return _spent; } }
    internal bool Closed { get { lock (_sync) return _closed; } }
    internal AdmissionBudget(string policyDigest, OperationCharge[] charges, EffectUnits current, EffectUnits allocation, bool removal = false)
    {
        Probe.Require(policyDigest == (removal ? ExperimentalPolicy.RemovalDigest : ExperimentalPolicy.Digest) && current.Fits(allocation) && allocation.Fits(EffectUnits.Limit)
            && charges.Length is > 0 and <= 256, "experimental-budget-input");
        Probe.Require(charges.All(p => p != null && p.Operation.Length is > 0 and <= 96 && p.Units.Nonnegative
            && p.Units.Admissions == 1 && p.MaximumAttempts is > 0 and <= 49088)
            && charges.Select(p => p.Operation).Distinct(StringComparer.Ordinal).Count() == charges.Length, "experimental-quota-input");
        _charges = charges.ToArray(); _attempts = new int[charges.Length]; _spent = current; _allocation = allocation;
    }
    internal bool TryAdmit(int operation)
    {
        if (Volatile.Read(ref _closed)) return false;
        lock (_sync)
        {
            if (_closed) return false;
            if (operation < 0 || operation >= _charges.Length) { _closed = true; return false; }
            var p = _charges[operation];
            // Subtraction after constructor validation avoids overflow, even at long.MaxValue inputs.
            if (_attempts[operation] >= p.MaximumAttempts || p.Units.Admissions > _allocation.Admissions-_spent.Admissions
                || p.Units.Contexts > _allocation.Contexts-_spent.Contexts || p.Units.Releases > _allocation.Releases-_spent.Releases)
            { _closed = true; return false; }
            _attempts[operation]++; _spent = EffectUnits.Add(_spent,p.Units); return true;
        }
    }
    internal void Close() { lock (_sync) _closed = true; }
    internal static void ValidateCombined(params EffectUnits[] allocations)
    {
        Probe.Require(allocations.Length == 4 && allocations.All(a => a.Nonnegative), "four-role-allocations");
        EffectUnits sum = default;
        foreach (var a in allocations) sum = EffectUnits.Add(sum,a);
        Probe.Require(sum.Fits(EffectUnits.Limit), "combined-experimental-allocation");
    }
}
