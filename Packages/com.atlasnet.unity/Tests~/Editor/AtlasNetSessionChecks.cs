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
        var pose = new SerializedObject(source.AddComponent<NetworkTransform>());
        pose.FindProperty("rotationWriter").intValue = (int)TransformWriter.Server;
        pose.ApplyModifiedPropertiesWithoutUndo();
        source.AddComponent<NetworkRigidbody>();
        source.AddComponent<NetworkInterestSource>();
        var controller = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(
            AssetDatabase.GenerateUniqueAssetPath("Assets/ProbeAnimator.controller"));
        controller.AddParameter("Shared", AnimatorControllerParameterType.Float);
        controller.AddParameter("Local", AnimatorControllerParameterType.Bool);
        controller.AddParameter("Driven", AnimatorControllerParameterType.Float);
        controller.AddParameter("Wave", AnimatorControllerParameterType.Trigger);
        controller.AddLayer("Overlay");
        foreach (var layer in controller.layers) layer.stateMachine.AddState("Idle");
        var curve = new AnimationClip { name = "Driven" };
        AnimationUtility.SetEditorCurve(curve, EditorCurveBinding.FloatCurve("", typeof(Animator), "Driven"),
            AnimationCurve.Linear(0, .25f, 1, .75f));
        AssetDatabase.AddObjectToAsset(curve, controller);
        controller.layers[0].stateMachine.defaultState.motion = curve;
        source.AddComponent<Animator>().runtimeAnimatorController = controller;
        source.AddComponent<NetworkAnimator>();
        AssetDatabase.SaveAssets();
        PrefabUtility.SaveAsPrefabAsset(source, "Assets/ProbeAvatar.prefab");
        Object.DestroyImmediate(source);
        SessionState.SetBool(Key, true);
        EditorApplication.EnterPlaymode();
    }

    static void Require(bool condition, string check)
    {
        if (!condition) throw new Exception(check);
    }

    static void CheckAnimation(NetworkObject prefab)
    {
        var copy = Object.Instantiate(prefab);
        var sync = copy.GetComponent<NetworkAnimator>();
        var settings = new SerializedObject(sync);
        settings.FindProperty("synchronizeLayerWeights").boolValue = true;
        var excluded = settings.FindProperty("excludedParameters");
        excluded.arraySize = 1;
        excluded.GetArrayElementAtIndex(0).stringValue = "Local";
        settings.ApplyModifiedPropertiesWithoutUndo();
        var animator = copy.GetComponent<Animator>();
        animator.Update(0);
        animator.SetFloat("Shared", 3);
        animator.SetBool("Local", true);
        animator.SetLayerWeight(1, .75f);
        var payload = sync.CaptureState();
        Require(animator.IsParameterControlledByCurve("Driven") &&
            !sync.IsParameterSynchronized(Animator.StringToHash("Driven")), "Curve parameter filtering");
        using (var reader = new NetReader(payload))
            Require(reader.ReadUShort() == 2, "Only Shared and the layer weight should be captured");
        animator.SetFloat("Shared", 0);
        animator.SetBool("Local", false);
        animator.SetLayerWeight(1, 0);
        typeof(NetworkAnimator).GetMethod("AcceptServerState", BindingFlags.NonPublic | BindingFlags.Instance)
            .Invoke(sync, new object[]{payload});
        Require(animator.GetFloat("Shared") == 3 && !animator.GetBool("Local") &&
            animator.GetLayerWeight(1) == .75f, "Selective parameters and layer weight round trip");
        Object.DestroyImmediate(copy.gameObject);
    }

    static void Verify()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ProbeAvatar.prefab").GetComponent<NetworkObject>();
        CheckAnimation(prefab);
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
        var endpoint = m.NetworkTransport;
        Require(!endpoint.OverrideWebSocketEndpoint && endpoint.WebSocketUrl=="ws://localhost:5919/", "Default WebSocket endpoint");
        endpoint.SetWebSocketEndpoint("play.example.com/socket",443,true);
        Require(endpoint.WebSocketUrl=="wss://play.example.com/socket" && m.Port==5919 && m.Address=="localhost", "Separate secure endpoint");
        try { endpoint.SetWebSocketEndpoint("https://play.example.com",5921,false); throw new Exception("Accepted TLS mismatch"); }
        catch (ArgumentException) { }
        Require(endpoint.WebSocketUrl=="wss://play.example.com/socket", "Invalid override changed endpoint");
        endpoint.SetWebSocketEndpoint("localhost",5921,false);
        Require(endpoint.WebSocketUrl=="ws://localhost:5921/", "Local WebSocket endpoint");
        endpoint.SetConnectionData("https://play.example.com/game",443);
        Require(endpoint.WebSocketUrl=="ws://localhost:5921/", "Override precedence");
        endpoint.ClearWebSocketEndpoint();
        Require(endpoint.WebSocketUrl=="wss://play.example.com/game", "Shared HTTPS endpoint");
        endpoint.SetConnectionData("localhost",5919);
        try { m.StartHost(); throw new Exception("Approval did not fail closed"); } catch(InvalidOperationException) { }
        Require(!m.IsRunning,"Rejected client started");
        m.ConnectionData = new byte[]{7};
        string rejected = null, disconnected = null;
        m.OnConnectionRejected += (id, reason) => rejected = reason;
        m.OnClientDisconnectCallback += id => disconnected = m.DisconnectReason;
        m.ConnectionApprovalCallback = (request, response) => response.Reason = "Maintenance";
        try { m.StartHost(); throw new Exception("Denied client started"); } catch (InvalidOperationException) { }
        Require(!m.IsRunning && rejected == "Maintenance" && disconnected == rejected && m.SpawnedCount == 0, "Rejection reason");
        NetworkManager.ConnectionApprovalResponse pending = null;
        m.ConnectionApprovalCallback = (request, response) =>
        {
            response.Pending = true;
            pending = response;
            response.Approved = request.ClientNetworkId.Value == 1 && request.Payload[0] == 7;
        };
        Require(!((INetworkBackendHost)m).EvaluateConnectionApproval(new SessionId(1), m.ConnectionData).Approved, "Synchronous pending");
        m.StartHost();
        Require(!m.IsConnectedClient && m.SpawnedCount == 0, "Pending admission");
        pending.Position = Vector3.right;
        pending.Rotation = Quaternion.Euler(0, 90, 0);
        pending.Pending = false;
        var loop = (IWorldBackend)typeof(NetworkManager).GetProperty("Backend", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(m);
        loop.PollAndTick(0);
        Require(m.LocalPlayer && m.LocalPlayer.transform.position == Vector3.right &&
            Quaternion.Angle(m.LocalPlayer.transform.rotation, pending.Rotation.Value) < .1f && m.DisconnectReason == "", "Delayed placement");
        m.Shutdown();
        m.StartHost();
        m.Shutdown();
        pending.Pending = false;
        loop.PollAndTick(0);
        Require(!m.IsRunning && m.SpawnedCount == 0, "Cancelled admission");
        m.StartHost();
        loop.GetType().GetField("deadline", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(loop, -1d);
        loop.PollAndTick(0);
        Require(!m.IsRunning && disconnected == "Connection approval timed out.", "Timeout");
        m.ConnectionApprovalCallback = (request, response) => { response.Approved = true; response.CreatePlayerObject = false; };
        Require(!((INetworkBackendHost)m).EvaluateConnectionApproval(new SessionId(1), m.ConnectionData).Approved, "Native actor required");
        m.StartHost();
        Require(m.IsConnectedClient && !m.LocalPlayer, "Loopback without player");
        m.Shutdown();
        m.ConnectionApprovalCallback = null;
        m.ConnectionApproval=(id,data)=>data.Length==1 && data[0]==7;
        m.StartHost();
        var triggers = m.LocalPlayer.GetComponent<NetworkAnimator>();
        var localAnimator = triggers.GetComponent<Animator>();
        int wave = Animator.StringToHash("Wave");
        triggers.SetTrigger("Wave");
        Require(localAnimator.GetBool(wave), "Set trigger");
        triggers.ResetTrigger(wave);
        Require(!localAnimator.GetBool(wave), "Reset by hash");
        triggers.SetTrigger(wave);
        triggers.ResetTrigger("Wave");
        Require(!localAnimator.GetBool(wave), "Reset by name");
        var physics = m.LocalPlayer.GetComponent<NetworkRigidbody>();
        var rigidbody = physics.GetComponent<Rigidbody>();
        Require(!rigidbody.isKinematic && !m.LocalPlayer.IsGhost && !m.LocalPlayer.IsOwnedByServer, "Writer body");
        physics.OnNetworkDespawn();
        Require(rigidbody.isKinematic, "Pooled body");
        physics.OnNetworkSpawn();
        Require(!rigidbody.isKinematic, "Reused writer body");
        Require(m.LocalPlayer && m.LocalPlayer.IsLocalPlayer && m.LocalPlayer.IsPlayerObject,"Player lifecycle");
        try { endpoint.SetWebSocketEndpoint("localhost",5921,false); throw new Exception("Changed active endpoint"); }
        catch (InvalidOperationException) { }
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
        var snapshot = ((INetworkBackendHost)m).CaptureReplicaSnapshot(m.LocalPlayer.EntityId,default);
        m.Shutdown();
        so.Update();
        so.FindProperty("editorLoopback").boolValue=false;
        so.ApplyModifiedPropertiesWithoutUndo();
        m.ValidateRegistry();
        var adapter=(NativeShardBackend)typeof(NetworkManager).GetProperty("Backend",internalMethod).GetValue(m);
        var ready = (byte[])typeof(NativeShardBackend).GetMethod("CreateReadyPayload",internalMethod).Invoke(adapter, null);
        Require(ready[0] == 3 && (ready[1] & 1) != 0 && BitConverter.ToDouble(ready, 2) == 8 &&
            BitConverter.ToDouble(ready, 10) == 1, "Binary v3 native interest settings");
        var clientField=typeof(NativeShardBackend).GetField("client",internalMethod);
        m.ConnectionApproval = null;
        m.ConnectionApprovalCallback = (request, response) => response.Reason = "World closed";
        var spawn = typeof(NativeShardBackend).GetMethod("SpawnPlayer", internalMethod);
        object SpawnRequest(string ticket) => Activator.CreateInstance(spawn.GetParameters()[0].ParameterType,
            new object[]{1UL, 12UL, 101UL, "", 1d, 2d, 3d, Array.Empty<byte>(), ticket});
        var request = SpawnRequest("");
        Require(!(bool)spawn.Invoke(adapter, new object[]{request}) && rejected == "World closed" &&
            m.SpawnedCount == 0 && m.DisconnectReason == "", "Native shard denial");
        clientField.SetValue(adapter,Activator.CreateInstance(clientField.FieldType,true));
        request = SpawnRequest("test-user");
        int checks = 0;
        m.ConnectionApprovalCallback = (request, response) =>
        {
            checks++;
            response.Approved = request.TicketUserId == "test-user" && request.Payload.Length == 0 && !request.IsSpectator;
            response.Pending = checks == 1;
            response.Position = new Vector3(4,5,6);
        };
        Require(!(bool)spawn.Invoke(adapter, new object[]{request}) && m.SpawnedCount == 0, "Pending shard decision");
        Require((bool)spawn.Invoke(adapter, new object[]{request}) &&
            m.GetPlayerObject(new SessionId(12)).transform.position == new Vector3(4,5,6), "Ticket subject and placement");
        Require((bool)spawn.Invoke(adapter, new object[]{request}) && checks == 2 && m.SpawnedCount == 1, "Spawn retry");
        ((INetworkBackendHost)m).ReportTransportFailure("Handshake rejected");
        Require(disconnected == "Handshake rejected" && !m.IsRunning, "Pre-session disconnect");
        ((INetworkBackendHost)m).ReportDisconnectReason("");
        m.ConnectionApprovalCallback = null;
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
        Packet(NativeShardBackend.SessionSignal,w=>{w.Write(11ul);w.Write((byte)12);w.Write(111ul);w.Write((byte)0);w.WriteRaw(body.ToArray());});
        Require(m.IsConnectedClient,"Native admission");
        void Header(NetWriter w){w.Write(123ul);w.Write(2ul);w.Write(1u);}
        void SpawnRemote()=>Packet(NativeShardBackend.SnapshotSignal,w=>{
             Header(w); w.Write(prefab.PrefabId);w.Write(12ul);w.Write(Vector3.zero);w.Write(Quaternion.identity);w.WriteBytes(snapshot);w.Write(3u);});
        void Interest(bool entering) => Packet(0x415509, w=>{ w.Write(123ul); w.Write(entering); });
        SpawnRemote();
        Require(m.SpawnedCount == 0, "Out-of-interest snapshot");
        Interest(true);
        Packet(0x415509, w=>w.Write(123u)); // A ping with the same low bits must leave interest intact.
        m.ClientReplicaFilter = (candidate, id, owner) =>
            candidate != prefab || id.Value != 123 || owner.Value != 12;
        SpawnRemote();
        Require(m.SpawnedCount==0,"Filtered replica created");
        m.ClientReplicaFilter = null;
        SpawnRemote();
        Require(m.SpawnedCount==1,"Native snapshot");
        var target=m.GetPlayerObject(new SessionId(12));
        void TriggerPacket(byte code) => Packet(NativeShardBackend.AnimatorSignal, w=>{
            Header(w);
            w.Write(target.GetComponent<NetworkAnimator>().BehaviourIndex);
            using var data = new NetWriter();
            data.Write((ushort)1); data.Write(wave); data.Write(code); data.Write((byte)0);
            w.WriteBytes(data.ToArray()); w.Write(3u);
        });
        TriggerPacket((byte)AnimatorControllerParameterType.Trigger);
        Require(target.GetComponent<Animator>().GetBool(wave), "Remote trigger");
        TriggerPacket(254);
        Require(!target.GetComponent<Animator>().GetBool(wave), "Remote reset on same tick");
        var receiveOwned=typeof(NativeShardBackend).GetMethod("ReceiveOwnedCommand",internalMethod);
        using var wrongOwner=new NetWriter();
        wrongOwner.Write(11ul);
        wrongOwner.Write((byte)0);
        wrongOwner.Write(777u);
        receiveOwned.Invoke(adapter,new object[]{target,wrongOwner.ToArray()});
        receiveOwned.Invoke(adapter,new object[]{target,Array.Empty<byte>()});
        Require(m.IsConnectedClient,"Invalid forwarding changed the session");
        var sendOwned=typeof(NativeShardBackend).GetMethod("SendOwnedCommand",internalMethod);
        sendOwned.Invoke(adapter,new object[]{new AtlasNet.EntityId(999), (byte)3, 456u,
            (Action<NetWriter>)(w=>w.Write(1234u)),NetworkDelivery.UnreliableSequenced});
        var client=clientField.GetValue(adapter);
        var outgoing=(System.Collections.Concurrent.ConcurrentQueue<byte[]>)client.GetType().GetField("Outgoing").GetValue(client);
        Require(outgoing.TryDequeue(out _) && outgoing.Count==1,"Ready and routed commands");
        Require(outgoing.TryDequeue(out var encoded),"Owned command queued");
        using var command=new NetReader(encoded);
        command.ReadRawBytes(21 + 15);
        Require(command.ReadByte()==byte.MaxValue && command.ReadUInt()==0x415510,"Routing marker");
        using var nested=new NetReader(command.ReadBytes());
        Require(nested.ReadULong()==999 && nested.ReadByte()==3 && nested.ReadUInt()==456 &&
            nested.ReadUInt()==1234 && !nested.HasRemaining,"Owned entity command body");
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
        Interest(false);
        SpawnRemote();
        Require(m.SpawnedCount==0,"Interest exit and stale snapshot");
        Interest(true);
        SpawnRemote();
        Require(m.SpawnedCount==1,"Interest re-entry");
        Packet(0x41550C,w=>{w.Write(123ul);w.Write(false);});
        Packet(0x41550C,w=>{w.Write(123ul);w.Write(true);});
        Packet(NativeShardBackend.SnapshotSignal,w=>{
            Header(w); w.Write(string.Empty); w.Write(prefab.PrefabId); w.Write(12ul); w.WriteBytes(snapshot); w.Write(5u);});
        Require(m.SpawnedCount==1 && m.GetPlayerObject(new SessionId(12)).GetComponent<Rigidbody>().isKinematic,
            "Pose-free replica and kinematic receiver");
        Packet(NativeShardBackend.SnapshotSignal,w=>{
            w.Write(111ul); w.Write(2ul); w.Write(1u); w.Write(prefab.PrefabId); w.Write(11ul);
            w.Write(Vector3.zero); w.Write(Quaternion.identity); w.WriteBytes(snapshot); w.Write(6u);});
        var ownedAnimation = m.LocalPlayer.GetComponent<NetworkAnimator>();
        var ownerConfig = new SerializedObject(ownedAnimation);
        ownerConfig.FindProperty("writer").intValue = (int)AnimatorWriter.Owner;
        ownerConfig.ApplyModifiedPropertiesWithoutUndo();
        ownedAnimation.SetTrigger(wave);
        ownedAnimation.ResetTrigger(wave);
        foreach (byte expected in new byte[] { (byte)AnimatorControllerParameterType.Trigger, 254 })
        {
            Require(outgoing.TryDequeue(out var sent), "Missing owner trigger command");
            using var envelope = new NetReader(sent);
            envelope.ReadRawBytes(21 + 15);
            Require(envelope.ReadByte() == ownedAnimation.BehaviourIndex, "Owner animation behaviour");
            uint method = envelope.ReadUInt();
            Require(ownedAnimation.GetRpcDelivery(method) == NetworkDelivery.ReliableOrdered, "Trigger delivery");
            using var args = new NetReader(envelope.ReadBytes());
            var message = args.ReadBytes();
            Require(message.Length == 8 && message[6] == expected, "Owner set/reset ordering");
        }
        AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(prefab.GetComponent<Animator>().runtimeAnimatorController));
        m.Shutdown();
        Debug.Log("ATLASNET_NATIVE_SIGNAL_OK");
        Require(!m.IsRunning && m.SpawnedCount==0,"Shutdown");
    }
}
