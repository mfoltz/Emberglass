using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Emberglass.API.Shared;
using Emberglass.CustomPrefabs;
using Emberglass.Network;
using Xunit;

namespace Emberglass.Tests.Network;

[Collection("Assembly setup")]
public class HarvestPresenceTests
{
    const string Age = "ProjectM.Age", Buffer = "ProjectM.RecipeRequirementBuffer";
    static string Fixture => Path.Combine(AppContext.BaseDirectory, "stock-fixture");
    static readonly (string action, bool inherited, string fault)[] Cases =
        (from action in new[]{"Ensure","Set","Clear","Remove"}
         from inherited in new[]{true,false}
         select (action,inherited,"none")).Concat(new[]{
            ("Ensure",true,"reverse"), ("Set",true,"reverse"), ("Clear",true,"missing"),
            ("Remove",true,"empty"), ("Ensure",false,"missing"), ("Ensure",true,"wrongAge"),
            ("Set",true,"wrongAge"), ("Remove",true,"extraAge"), ("Ensure",true,"differentSource")
         }).ToArray();

    static byte[] Amounts(params int[] values) =>
        values.SelectMany(n => BitConverter.GetBytes(0).Concat(BitConverter.GetBytes(n))).ToArray();

    sealed class Root : IStockRootTarget
    {
        public Dictionary<string,byte[]> Fields = new();
        public Root Copy() => new() { Fields = Fields.ToDictionary(k=>k.Key,k=>k.Value.ToArray()) };
        public string Snapshot() => JsonSerializer.Serialize(Fields);
        public byte[]? Read(StockRow row) => Fields.GetValueOrDefault(row.Name)?.ToArray();
        public void Ensure(StockRow row) => Fields.TryAdd(row.Name, new byte[row.Buffer ? 0 : row.Size]);
        public void Remove(StockRow row) => Fields.Remove(row.Name);
        public void Write(StockRow row) => Fields[row.Name] = row.Bytes.ToArray();
    }

    static Root Source(string action,bool inherited)
    {
        var root=new Root();
        root.Fields.Add("untouched",new byte[]{81,22});
        if(inherited)
        {
            root.Fields.Add(Age,BitConverter.GetBytes(action=="Ensure" ? 9.5f : 17f));
            root.Fields.Add(Buffer, action=="Ensure" ? Amounts(2,6) : Amounts(7,3));
        }
        return root;
    }

    static void CheckClone(Root clone,string action,bool inherited)
    {
        Assert.Equal(new byte[]{81,22},clone.Fields["untouched"]);
        if(action=="Remove")
        {
            Assert.False(clone.Fields.ContainsKey(Age));
            Assert.False(clone.Fields.ContainsKey(Buffer));
            return;
        }
        Assert.Equal(action=="Ensure" && !inherited ? 0f : 9.5f,BitConverter.ToSingle(clone.Fields[Age]));
        Assert.Equal(action=="Clear" || (action=="Ensure" && !inherited) ? Amounts() : Amounts(2,6),clone.Fields[Buffer]);
    }

    static void Layouts(string side)
    {
        foreach(var name in new[]{"Stunlock.Core","ProjectM.Shared"})
            Assembly.LoadFrom(Path.Combine(Fixture,side,name+".dll"));
    }
    static void Send<T>(string file,T packet) where T:class =>
        File.WriteAllBytes(file,Serialization.GetPacker(typeof(T))(packet));
    static T Receive<T>(string file) => (T)Serialization.GetUnpacker(typeof(T))(File.ReadAllBytes(file));

    [Fact]
    public void ServerAuthorRoundTrip()
    {
        if (StockFixtureProcess.RunInServer(nameof(ServerAuthorRoundTrip))) return;
        Layouts("server");
        var author=Assembly.LoadFrom(Path.Combine(Fixture,"server","HarvestAuthor.dll")).GetType("HarvestAuthor.RecipeEdits",true)!;
        var notices=author.GetField("Notices")!;
        int initialCount=(int)notices.GetValue(null)!;
        var cases=new List<PrefabRecipe>();
        var path=Directory.CreateDirectory(Path.Combine(Fixture,Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            foreach(var (action,inherited,fault) in Cases)
            {
                var recipe=(PrefabRecipe)author.GetMethod("Case")!.Invoke(null,new object[]{action,$"case{cases.Count}"})!;
                author.GetMethod("Observe")!.Invoke(null,new object[]{recipe});
                var stock=Source(action,inherited);
                var initial=stock.Snapshot();
                var plan=recipe.StockPlan!;
                var expected=plan.Expected(stock.Read);
                var clone=stock.Copy();
                Assert.Equal(expected,plan.Apply(clone));
                CheckClone(clone,action,inherited);
                Assert.Equal(initial,stock.Snapshot());
                recipe.ExpectedClientDigest=plan.Readback(clone.Read);
                cases.Add(recipe);
                PrefabOffers.ServerRegistered(recipe.GeneratedPrefabGuid);
            }
            var packets=new Dictionary<int,CustomPrefabMirrorRecipePacket>();
            PrefabOffers.Connected(17,p => packets.Add(p.GeneratedPrefabGuid,p));
            Assert.Equal(Cases.Length,packets.Count);
            for(int i=0;i<cases.Count;i++) Send(Path.Combine(path,$"{i}.offer"), packets[cases[i].GeneratedPrefabGuid]);
            var start=new ProcessStartInfo("dotnet"){UseShellExecute=false};
            start.Environment[StockFixtureProcess.Role] = "client";
            start.ArgumentList.Add("vstest");
            start.ArgumentList.Add(typeof(HarvestPresenceTests).Assembly.Location);
            start.ArgumentList.Add("--Tests:PresenceCoreOnlyClient");
            start.Environment["PRESENCE_EXCHANGE"]=path;
            using var client=Process.Start(start)!;
            Assert.True(client.WaitForExit(60000));
            Assert.Equal(0,client.ExitCode);


            var results=new List<object>();
            for(int i=0;i<cases.Count;i++)
            {
                var ack=Receive<CustomPrefabMirrorAckPacket>(Path.Combine(path,$"{i}.ack"));
                bool pass=Cases[i].fault=="none";
                Assert.Equal(pass,ack.Succeeded);
                int before=(int)notices.GetValue(null)!;
                Assert.False(PrefabOffers.Acknowledge(18,ack));
                Assert.Equal(pass,PrefabOffers.Acknowledge(17,ack));
                Assert.False(PrefabOffers.Acknowledge(17,ack));
                Assert.Equal(pass,cases[i].IsReady(17));
                int delta=(int)notices.GetValue(null)!-before;
                Assert.Equal(pass?1:0,delta);
                results.Add(new { Cases[i].action,Cases[i].inherited,Cases[i].fault,ack.Succeeded,notifications=delta });
            }
            Assert.Equal(8,(int)notices.GetValue(null)!-initialCount);
            File.WriteAllText(Path.Combine(path,"results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        }
        finally { PrefabOffers.Reset(); notices.SetValue(null,initialCount); }
    }

    [Fact]
    public void PresenceCoreOnlyClient()
    {
        var path=Environment.GetEnvironmentVariable("PRESENCE_EXCHANGE");
        if(path==null)return;
        Layouts("client");
        for(int i=0;i<Cases.Length;i++)
        {
            var (action,inherited,fault)=Cases[i];
            var packet=Receive<CustomPrefabMirrorRecipePacket>(Path.Combine(path,$"{i}.offer"));
            Assert.True(CustomPrefabMirrorCoordinator.TryCreateRegistration(packet,out _,out _));
            Assert.True(packet.TryReadStock(out var plan));
            var stock=Source(action,inherited);
            if(fault=="differentSource")stock.Fields[Buffer]=Amounts(11,9);
            var initial=stock.Snapshot();
            var clone=stock.Copy();
            var expected=plan.Expected(stock.Read);
            bool compatible=expected==plan.OfferedStateDigest;
            string? actual=null;
            if(compatible)
            {
                Assert.Equal(expected,plan.Apply(clone));
                CheckClone(clone,action,inherited);
                switch(fault)
                {
                    case "reverse": clone.Fields[Buffer]=Amounts(6,2); break;
                    case "empty": clone.Fields[Buffer]=Amounts(); break;
                    case "missing": clone.Fields.Remove(Buffer); break;
                    case "wrongAge": case "extraAge": clone.Fields[Age]=BitConverter.GetBytes(10f); break;
                }
                actual=plan.Readback(clone.Read);
            }
            bool ok=compatible && actual!=null && expected==actual;
            Assert.Equal(fault=="none",ok);
            Assert.Equal(initial,stock.Snapshot());
            Send(Path.Combine(path,$"{i}.ack"),new CustomPrefabMirrorAckPacket(packet.ProviderId,packet.GeneratedPrefabGuid,ok,"registered clone readback")
                {OfferId=packet.OfferId,Revision=packet.Revision,RootDigest=ok?actual:null});
        }
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(),a=>a.GetName().Name is "HarvestAuthor" or "StockAuthor");
    }
}
