#nullable enable

using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using Emberglass.Network;
using Il2CppInterop.Runtime;
using ProjectM;
using ProjectM.Network;
using Stunlock.Core;
using Unity.Collections;
using Unity.Entities;

namespace Emberglass.CustomPrefabs.StoneReload;

// Historical launcher source for the client implementation at 32d240e.
// Use that revision's source together when reconstructing the proof.
internal static partial class StoneClient
{
    internal static void Activate()
    {
        string? path=Environment.GetEnvironmentVariable(Probe.ClientActivationVariable);
        if(path==null)return;
        try
        {
            var host=Budget.Begin(ClientWork.Host);
            Probe.Require(path==Probe.ClientActivationFile && Environment.ProcessPath==Probe.ClientImage,"client-activation-path");
            string? nonce=Environment.GetEnvironmentVariable(Probe.NonceVariable);
            string? keyText=Environment.GetEnvironmentVariable(Probe.ClientKeyVariable);
            Probe.Require(Probe.IsNonce(nonce) && Probe.IsNonce(keyText),"client-activation-key");
            byte[] key=Convert.FromHexString(keyText!);
            Environment.SetEnvironmentVariable(Probe.ClientKeyVariable,null);
            SealedActivation envelope;
            string digest;
            try
            {
                envelope=Probe.Read<SealedActivation>(path,4096,out digest);
                Probe.Require(envelope.Authentic(key),"client-activation-mac");
            }
            finally { CryptographicOperations.ZeroMemory(key); }
            using var self=host.Read(Process.GetCurrentProcess);
            var stamp=new OwnerStamp(nonce!,checked((uint)self.Id),host.Read(()=>self.StartTime.ToFileTimeUtc()),Environment.ProcessPath!);
            Probe.Require(envelope.Body.Valid(stamp,DateTime.UtcNow.Ticks)
                && Probe.Read<StoneIndexReceipt>(Probe.IndexFile,4096,out string proofHash)==envelope.Body.Server
                && proofHash==envelope.Body.ServerEvidenceHash,"client-activation-bind");
            activation = envelope.Body;
            activationHash=digest;
            InstallHooks();
            _ = Budget.Begin(ClientWork.Record);
            Probe.Write(Probe.ClientInstalledFile, new ClientInstalled(envelope.Body.Client, digest));
        }
        catch(Exception failure) when (activation != null) { Refuse(StoneStage.Install,failure); }
    }
}
