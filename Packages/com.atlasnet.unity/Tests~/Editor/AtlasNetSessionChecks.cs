using UnityEngine;
using UnityEditor;
using AtlasNet;
using System.Reflection;
using System;
using Object = UnityEngine.Object;

[InitializeOnLoad]
public static class AtlasNetSessionChecks
{
    const string Key = "AtlasNetSessionChecks";
    static AtlasNetSessionChecks()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key, false)) return;
            SessionState.SetBool(Key, false);
            try { Verify(); AssetDatabase.DeleteAsset("Assets/ProbeAvatar.prefab"); Debug.Log("ATLASNET_PLAYMODE_OK"); EditorApplication.Exit(0); }
            catch (Exception ex) { Debug.LogException(ex); EditorApplication.Exit(1); }
        };
    }

    public static void Run()
    {
        UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
        if (AssetDatabase.LoadMainAssetAtPath("Assets/ProbeAvatar.prefab")) throw new Exception("Use a clean disposable test project");
        var source = new GameObject("TestAvatar");
        source.AddComponent<NetworkObject>();
        source.AddComponent<NetworkTransform>();
        PrefabUtility.SaveAsPrefabAsset(source, "Assets/ProbeAvatar.prefab");
        Object.DestroyImmediate(source);
        SessionState.SetBool(Key, true);
        EditorApplication.EnterPlaymode();
    }

    static void Require(bool condition, string check)
    {
        if (!condition) throw new Exception(check);
    }

    static void Verify()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ProbeAvatar.prefab").GetComponent<NetworkObject>();
        var go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.atlasnet.unity/Runtime/AtlasNetManager.prefab"));
        var m = go.GetComponent<NetworkManager>();
        var list = ScriptableObject.CreateInstance<NetworkPrefabsList>();
        var ls = new SerializedObject(list);
        var a = ls.FindProperty("prefabs");
        a.arraySize=1;
        a.GetArrayElementAtIndex(0).objectReferenceValue=prefab;
        ls.ApplyModifiedPropertiesWithoutUndo();
        var so = new SerializedObject(m);
        so.FindProperty("playerPrefab").objectReferenceValue=prefab;
        a=so.FindProperty("networkPrefabsLists");
        a.arraySize=1;
        a.GetArrayElementAtIndex(0).objectReferenceValue=list;
        so.FindProperty("editorLoopback").boolValue=true;
        so.FindProperty("connectionApproval").boolValue=true;
        so.ApplyModifiedPropertiesWithoutUndo();
        Require(m.UsesEditorLoopback && NetworkManager.Singleton==m,"Manager initialization");
        m.NetworkTransport.SetConnectionData("localhost", 5919);
        Require(m.Port==5919 && m.Address=="localhost","Transport endpoint");
        try { m.StartHost(); throw new Exception("Approval did not fail closed"); } catch(InvalidOperationException) { }
        Require(!m.IsRunning,"Rejected client started");
        m.ConnectionData = new byte[]{7};
        m.ConnectionApproval=(id,data)=>data.Length==1 && data[0]==7;
        m.StartHost();
        Require(m.LocalPlayer && m.LocalPlayer.IsLocalPlayer && m.LocalPlayer.IsPlayerObject,"Player lifecycle");
        Require(prefab.SpawnAsPlayerObject(m.LocalSession)==m.LocalPlayer && m.SpawnedCount==1,"Duplicate player");
        var nt=m.LocalPlayer.GetComponent<NetworkTransform>();
        nt.Teleport(Vector3.one,Quaternion.identity, Vector3.one);
        Require(nt.transform.position==Vector3.one,"Teleport");
        var codec=typeof(NetworkManager).Assembly.GetType("AtlasNet.Native.TransformDelta");
        var methods=BindingFlags.Static|BindingFlags.NonPublic;
        for(int mode=0;mode<8;mode++)
        for(byte channels=1;channels<=7;channels++)
        {
            nt.CompactDeltas=(mode&1)!=0;
            nt.UseQuaternionCompression=(mode&2)!=0;
            nt.UseHalfFloatPrecision=(mode&4)!=0;
            var q=Quaternion.Euler(20,60,12);
            using var w=new NetWriter();
            codec.GetMethod("Write",methods).Invoke(null,new object[]{w,nt,channels,Vector3.one,q,Vector3.one*3});
            w.Write(123u);
            var data=w.ToArray();
            Require(AtlasNet.Native.NativeReplicationSamples.TryReadTransformTick(data,out var tick)&&tick==123,"Tick offset");
            using var reader=new NetReader(data);
            byte mask=reader.ReadByte();
            var args=new object[]{reader,mask};
            if(mode==0 || (channels&1)!=0)Require((Vector3)codec.GetMethod("ReadVector",methods).Invoke(null,args)==Vector3.one,"Position");
            if(mode==0 || (channels&2)!=0)Require(Quaternion.Angle(q,(Quaternion)codec.GetMethod("ReadRotation",methods).Invoke(null,args))<0.1f,"Rotation");
            if((channels&4)!=0)Require((Vector3)codec.GetMethod("ReadVector",methods).Invoke(null,args)==Vector3.one*3,"Scale");
            Require(reader.ReadUInt()==123 && !reader.HasRemaining,"Wire length");
        }
        var internalMethod = BindingFlags.NonPublic | BindingFlags.Instance;
        var send = typeof(NetworkManager).GetMethod("WriteSessionSettings",internalMethod);
        var read = typeof(NetworkManager).GetMethod("ReadSessionSettings",internalMethod);
        using var body = new NetWriter();
        send.Invoke(m,new object[]{body});
        void Check(byte[] bytes, bool accept)
        {
            using var reader = new NetReader(bytes);
            try { read.Invoke(m,new object[]{reader}); Require(accept,"Mismatch was accepted"); }
            catch (TargetInvocationException ex) when (!accept && ex.InnerException is System.IO.IOException) {}
        }
        Check(body.ToArray(),true);
        foreach(int i in new[]{0,5,13}){
            var bytes=body.ToArray();
            bytes[i]^=1;
            Check(bytes,false);
        }
        Check(Array.Empty<byte>(),false);
        int disconnects=0;
        m.OnClientDisconnectCallback+=_=>disconnects++;
        m.Shutdown();
        Require(disconnects==1,"Missing disconnect");
        m.StartHost();
        Require(m.LocalPlayer && m.SpawnedCount==1,"Reconnect");
        var snapshot = m.CaptureReplicaSnapshot(m.LocalPlayer.EntityId,default);
        m.Shutdown();
        so.Update();
        so.FindProperty("editorLoopback").boolValue=false;
        so.ApplyModifiedPropertiesWithoutUndo();
        m.ValidateRegistry();
        var adapter=(NativeShardBackend)typeof(NetworkManager).GetProperty("Backend",internalMethod).GetValue(m);
        var clientField=typeof(NativeShardBackend).GetField("client",internalMethod);
        clientField.SetValue(adapter,Activator.CreateInstance(clientField.FieldType,true));
        void Packet(uint signal, Action<NetWriter> fill){
            using var data=new NetWriter();
            fill(data);
            using var frame=new NetWriter();
            frame.Write(signal);
            frame.Write(1u);
            frame.WriteBytes(data.ToArray());
            var packet=NativeShardBackend.EncodeClientPacket(7,1,frame.ToArray());
            typeof(NativeShardBackend).GetMethod("ReceiveClientSignal",internalMethod).Invoke(adapter,new object[]{packet,false,0,-1,false});
        }
        Packet(NativeShardBackend.SessionSignal,w=>{w.Write(11ul);w.Write((byte)0);w.Write(111ul);w.Write((byte)0);w.WriteRaw(body.ToArray());});
        Require(m.IsConnectedClient,"Native admission");
        void Header(NetWriter w){w.Write(123ul);w.Write(2ul);w.Write(1u);}
        void SpawnRemote()=>Packet(NativeShardBackend.SnapshotSignal,w=>{
             Header(w); w.Write(prefab.PrefabId);w.Write(12ul);w.Write(Vector3.zero);w.Write(Quaternion.identity);w.WriteBytes(snapshot);w.Write(3u);});
        SpawnRemote();
        Require(m.SpawnedCount==1,"Native snapshot");
        Packet(NativeShardBackend.TransformSignal,w=>{
             Header(w); w.Write((byte)0);
             var tr=m.GetPlayerObject(new SessionId(12)).GetComponent<NetworkTransform>();
             tr.UseHalfFloatPrecision=true;
             codec.GetMethod("Write",methods).Invoke(null,new object[]{w,tr,(byte)9,Vector3.one*4,Quaternion.identity,Vector3.one});
             w.Write(4u);});
        Require(m.GetPlayerObject(new SessionId(12)).transform.position==Vector3.one*4,"Remote teleport");
        Packet(0x41550C,w=>{w.Write(123ul);w.Write(false);});
        SpawnRemote();
        Require(m.SpawnedCount==0,"Hidden replica");
        Packet(0x41550C,w=>{w.Write(123ul);w.Write(true);});
        SpawnRemote();
        Require(m.SpawnedCount==1,"Visible replica");
        m.Shutdown();
        Debug.Log("ATLASNET_NATIVE_SIGNAL_OK");
        Require(!m.IsRunning && m.SpawnedCount==0,"Shutdown");
    }
}
