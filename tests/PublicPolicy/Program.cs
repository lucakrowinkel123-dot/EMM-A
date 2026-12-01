using System;
using EMMA3.Client;
class PolicyTests
{
    static FleetMember Member(int id) => new FleetMember { Commander=id, Pilot=id+1, Grid=id+2, Connector=id+3, Remote=id+4, PathTimer=id+5, InfoTimer=id+6 };
    static void Check(bool ok, string detail) { if (!ok) throw new Exception(detail); }
    static void Main()
    {
        var roster=new FleetRoster("carrier");
        Check(roster.Register(Member(1), true, false, out var first), "first registration");
        string initial=roster.Save();
        Check(!roster.Register(Member(20),true,false,out _) && roster.Save()==initial,"second registration mutated the roster");
        var deployed=Member(30); deployed.Identity=first.Identity; first.StoredBay=first.HomeBay;
        Check(roster.Register(deployed,false,true,out var bound) && bound.Identity==first.Identity && bound.StoredBay<0,"tracked deployment");
        first.Lost=true;
        Check(roster.Register(Member(50),true,false,out var replacement) && replacement.Identity=="carrier/2","replace lost Miner");
        Check(SetupPackageCommand.TryRead("/emma setup-check 4",out _,out int count) && count<0,"multi-Miner setup");
        Check(SetupPackageCommand.TryRead("/emma setup-check 1",out _,out count) && count==1,"one-Miner setup");
        Check(roster.AcceptsAssignment(1,replacement.Identity) && !roster.AcceptsAssignment(2,replacement.Identity) && !roster.AcceptsAssignment(1,"other/1"),"scope check");
        string historical=initial.Replace("roster|2|carrier|1","roster|2|carrier|2")+"\nm|carrier/2|20|21|22|23|24|25|26|-1|0|0|1";
        Check(FleetRoster.TryLoad(historical,out var prior) && prior.Save()==historical && prior.ActiveCount==2,"preserve historical roster");
        Check(!prior.AcceptsAssignment(1,"carrier/1") && !prior.Register(Member(1),true,false,out _) && prior.Save()==historical,"hold multi-Miner checkpoint");
        var dir=System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid().ToString());
        System.IO.Directory.CreateDirectory(dir);
        string[] names={"CarrierCommander","CarrierPilot","CarrierLcd","CarrierFleet","MinerCommander","MinerPilot"};
        string[] files={"EMM-A Carrier.txt","EMM-A Carrier Pilot.txt","EMM-A Carrier LCD.txt","EMM-A Carrier Fleet.txt","EMM-A Miner.txt","EMM-A Miner Pilot.txt"};
        var records=new System.Collections.Generic.List<object>();
        for(int i=0;i<names.Length;i++) {
            var bytes=System.Text.Encoding.UTF8.GetBytes(names[i]);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,files[i]),bytes);
            records.Add(new {role=names[i],file=files[i],characters=bytes.Length,version="0.10.30B",sha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))});
        }
        var manifest=System.Text.Json.JsonSerializer.Serialize(records);
        var path=System.IO.Path.Combine(dir,"module-build.json");
        System.IO.File.WriteAllText(path,manifest);
        Check(SetupProgramPackage.Read(dir)["CarrierFleet"]=="CarrierFleet","public six-role manifest");
        System.IO.File.WriteAllText(path,manifest.Replace("0.10.30B","0.10.30"));
        bool rejected=false;
        try { SetupProgramPackage.Read(dir); } catch (System.IO.InvalidDataException) { rejected=true; }
        Check(rejected,"private package accepted");
        var claims=new DestinationClaims();
        Check(claims.Publish("Typhon","target") && !claims.Publish("Varuna","target") && !claims.Release("Varuna","target"),"local claim scope");
        Check(claims.Release("Typhon","target") && claims.Publish("Varuna","target"),"local claim release");
        Console.WriteLine("Public registration, deployment, replacement and setup passed.");
    }
}