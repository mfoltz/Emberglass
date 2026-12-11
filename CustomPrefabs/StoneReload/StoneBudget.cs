#nullable enable

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace Emberglass.CustomPrefabs.StoneReload;

internal static class ExperimentalPolicy
{
    private const string StockSettingsDigest = "93BB9BA99B087C24503A51D8E142ADFEAA74A5327E6FD885D9C558F717693A74";
    internal const string Schedule = "stone-config-reload.p1|server760|client592|records4:4+fault1|supervisor609|stop1x32|settings600-0:" + StockSettingsDigest;
    internal static readonly string Digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Schedule)));
    internal static readonly string RemovalDigest = Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(Schedule + "|stone1-removal-v2|stream18+owner58|wait599|remove73|observe43|slots35")));
}

internal enum StoneWork { Host, Install, Source, Post, Readback, Wait, Remap, Record, InventoryWait, InventoryDispatch, InventoryOperation, PreLoadReadback, ObserveRemoval }

internal sealed class StoneBudget
{
    private static readonly EffectUnits Server = new(4096, 2048, 0);
    private static readonly OperationCharge[] ReloadSchedule =
    {
        Row("host", 16), Row("install", 40), Row("source", 32, 12), Row("post", 40),
        Row("readback", 80), Row("wait", 0, 300), Row("remap", 4), Row("record", 0, 4),
        Row("inventory-wait", 0, 600), Row("inventory-dispatch", 4), Row("inventory-read", 112), Row("preload-readback", 80)
    };
    private readonly OperationCharge[] schedule;
    private readonly AdmissionBudget account;
    private readonly AdmissionBudget refusal;
    internal StoneBudget(bool removal = false)
    {
        schedule = removal ? (OperationCharge[])ReloadSchedule.Clone() : ReloadSchedule;
        string policy = ExperimentalPolicy.Digest;
        if (removal)
        {
            Array.Resize(ref schedule, (int)StoneWork.ObserveRemoval + 1);
            schedule[(int)StoneWork.Readback] = Row("loader-owner-readback", 76);
            schedule[(int)StoneWork.InventoryWait] = Row("removal-wait", 0, 599);
            schedule[(int)StoneWork.InventoryOperation] = Row("remove", 73);
            schedule[(int)StoneWork.ObserveRemoval] = Row("observe-removal", 43);
            policy = ExperimentalPolicy.RemovalDigest;
        }
        account = new(policy, schedule, new(2, 0, 0), new(4095, 2048, 0), removal);
        refusal = new(policy, new[] { Row("refusal-record", 0) }, default, new(1, 0, 0), removal);
    }
    internal bool AdmitRefusal()
    {
        account.Close();
        return refusal.TryAdmit(0);
    }
    private static OperationCharge Row(string name, int contexts, int attempts = 1)
        => new(name, new(1, contexts, 0), attempts);
    internal Credit Begin(StoneWork work)
    {
        int row = (int)work;
        Probe.Require(account.TryAdmit(row), "stone-work-not-admitted");
        return new((int)schedule[row].Units.Contexts);
    }
    internal sealed class Credit(int limit)
    {
        private readonly int thread = Environment.CurrentManagedThreadId;
        private int remaining = limit;
        internal void Charge()
        {
            Probe.Require(thread == Environment.CurrentManagedThreadId && remaining > 0, "stone-context-denied");
            remaining--;
        }
        internal T Read<T>(Func<T> read, [CallerArgumentExpression(nameof(read))] string site = "")
        {
            Charge();
            try { return read(); }
            catch (Exception failure) when (failure is not StoneCheckFailure)
            {
                throw new StoneCallFailure(site, failure);
            }
        }
    }
    internal static EffectUnits Check(bool removal = false)
    {
        AdmissionBudget.ValidateCombined(Server, ClientStoneBudget.Allocation, new(8192, 0, 32), new(32704, 0, 32));
        var b = new StoneBudget(removal);
        for (int row = 0; row < b.schedule.Length; row++)
            for (int i = 0; i < b.schedule[row].MaximumAttempts; i++)
            {
                var c = b.Begin((StoneWork)row);
                for (int j = 0; j < b.schedule[row].Units.Contexts; j++) c.Charge();
            }
        Probe.Require(!b.account.TryAdmit((int)StoneWork.Post) && b.account.Closed, "stone-budget-reopen");
        Probe.Require(b.AdmitRefusal() && !b.AdmitRefusal() && !b.account.TryAdmit((int)StoneWork.Readback), "stone-refusal-reservation");
        return EffectUnits.Add(b.account.Spent, b.refusal.Spent);
    }
}

internal enum ClientWork { Host, Install, Source, Post, Receive, Return, Record, PresentationPost, PresentationEntry, PresentationReturn }

internal sealed class ClientStoneBudget
{
    internal static readonly EffectUnits Allocation = new(4096, 2048, 0);
    private static readonly OperationCharge[] Schedule =
    {
        Row("host",16), Row("install",24), Row("source",32,12), Row("post",32),
        Row("receive",48), Row("return",8), Row("record",0,4), Row("presentation-post",32),
        Row("presentation-entry",24), Row("presentation-return",24)
    };
    private static OperationCharge Row(string name,int contexts,int attempts=1) => new(name,new(1,contexts,0),attempts);
    private readonly AdmissionBudget ordinary = new(ExperimentalPolicy.Digest, Schedule, new(2,0,0), new(4095,2048,0));
    private readonly AdmissionBudget terminal = new(ExperimentalPolicy.Digest,new[]{Row("refusal",0)},default,new(1,0,0));
    internal StoneBudget.Credit Begin(ClientWork work)
    {
        int slot=(int)work;
        Probe.Require(ordinary.TryAdmit(slot),"stone-client-work-denied");
        return new((int)Schedule[slot].Units.Contexts);
    }
    internal bool Refusal()
    {
        ordinary.Close();
        return terminal.TryAdmit(0);
    }
    internal static EffectUnits Check()
    {
        var test=new ClientStoneBudget();
        foreach(var work in Enum.GetValues<ClientWork>())
            for(int n=0;n<Schedule[(int)work].MaximumAttempts;n++)
            {
                var credit=test.Begin(work);
                for(int i=0;i<Schedule[(int)work].Units.Contexts;i++)credit.Charge();
            }
        Probe.Require(!test.ordinary.TryAdmit((int)ClientWork.Receive) && test.Refusal() && !test.Refusal(),"client-closed-admission");
        return EffectUnits.Add(test.ordinary.Spent,test.terminal.Spent);
    }
}
