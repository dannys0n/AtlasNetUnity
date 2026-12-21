using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AtlasNet.Editor
{
    [CustomEditor(typeof(NetworkDiagnostics))]
    internal sealed class NetworkDiagnosticsEditor : UnityEditor.Editor
    {
        public override bool RequiresConstantRepaint() => Application.isPlaying;
        public override void OnInspectorGUI()
        {
            var d = (NetworkDiagnostics)target;
            EditorGUILayout.LabelField("Client traffic", $"{d.ReceivedKiBPerSecond:F1} KiB/s in, {d.SentKiBPerSecond:F1} KiB/s out");
            EditorGUILayout.LabelField("Round Trip", d.RoundTripMilliseconds < 0 ? "Unavailable" : $"{d.RoundTripMilliseconds:F0} ms");
            EditorGUILayout.LabelField("Local Replicas", d.Replicas.ToString());
        }
    }

    [CustomEditor(typeof(NetworkSimulator))]
    internal sealed class NetworkSimulatorEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            EditorGUILayout.HelpBox("Simulates inbound client signals after transport in Play Mode and development builds. Attach before connecting.", MessageType.Info);
            DrawDefaultInspector();
        }
    }

    [CustomEditor(typeof(AtlasNetTransport))]
    internal sealed class AtlasNetTransportEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var transport = (AtlasNetTransport)target;
            var manager = transport.GetComponent<NetworkManager>();
            using (new EditorGUI.DisabledScope(Application.isPlaying && manager && manager.IsRunning))
            {
                serializedObject.Update();
                EditorGUILayout.LabelField("Connection Data", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(serializedObject.FindProperty("address"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("port"));

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Web Clients", EditorStyles.boldLabel);
                var separate = serializedObject.FindProperty("overrideWebSocketEndpoint");
                EditorGUILayout.PropertyField(separate, new GUIContent("Override WebSocket Endpoint",
                    "Use a separate address for Web builds. Native clients retain the UDP endpoint above."));
                if (separate.boolValue)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("webSocketAddress"), new GUIContent("Address", "Host and optional proxy path, without scheme or port."));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("webSocketPort"), new GUIContent("Port"));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("useSecureWebSockets"), new GUIContent("Use Secure WebSockets", "Connect via wss. Requires a TLS endpoint."));
                    }
                }

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Timeouts", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(serializedObject.FindProperty("connectTimeout"), new GUIContent("Connect Timeout (s)", "Wait for the handshake and initial session response."));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("disconnectTimeout"), new GUIContent("Disconnect Timeout (s)", "Zero disables the Unity inactivity watchdog. Ingress limits still apply."));
                serializedObject.ApplyModifiedProperties();
            }
            if (transport.OverrideWebSocketEndpoint)
            {
                try { _ = transport.WebSocketUrl; }
                catch (System.ArgumentException error) { EditorGUILayout.HelpBox(error.Message, MessageType.Error); }
            }
            else EditorGUILayout.HelpBox("Browser clients use Connection Data. Enable the override when your WebSocket listener uses a different endpoint.", MessageType.None);
        }
    }

    [CustomEditor(typeof(NetworkManager))]
    [CanEditMultipleObjects]
    internal sealed class NetworkManagerEditor : UnityEditor.Editor
    {
        private bool showAdvanced, showExperimental;


        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            bool running = false;
            if (EditorApplication.isPlaying)
                foreach (NetworkManager managerTarget in targets)
                    running |= managerTarget.IsRunning;

            using (new EditorGUI.DisabledScope(running))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("runInBackground"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("logLevel"), new GUIContent("Log Level"));

            using (new EditorGUI.DisabledScope(running))
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Network Settings", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(serializedObject.FindProperty("protocolVersion"));
                if (targets.Length == 1)
                {
                    using (new EditorGUI.DisabledScope(true))
                        EditorGUILayout.ObjectField(new GUIContent("Network Transport", "The AtlasNet Transport on this GameObject supplies client endpoints."),
                            ((NetworkManager)target).NetworkTransport, typeof(AtlasNetTransport), true);
                }
                if (targets.Length == 1 && !((NetworkManager)target).NetworkTransport)
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("localAddress"));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("port"));
                    if (GUILayout.Button("Add AtlasNet Transport"))
                        Undo.AddComponent<AtlasNetTransport>(((NetworkManager)target).gameObject);
                }
                EditorGUILayout.PropertyField(serializedObject.FindProperty("tickRate"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("connectionApproval"));

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Prefab Settings", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(serializedObject.FindProperty("forceSamePrefabs"));
                var player = serializedObject.FindProperty("playerPrefab");
                var lists = serializedObject.FindProperty("networkPrefabsLists");
                EditorGUILayout.PropertyField(player, new GUIContent("Default Player Prefab"));
                EditorGUILayout.PropertyField(lists, new GUIContent("Network Prefabs Lists"), true);
                if (!serializedObject.isEditingMultipleObjects)
                {
                    if (lists.arraySize == 0)
                        EditorGUILayout.HelpBox("Assign a Network Prefabs List before spawning registered prefabs.", MessageType.Warning);
                    else if (player.objectReferenceValue is NetworkObject playerObject && !IsRegistered(playerObject, lists))
                        EditorGUILayout.HelpBox("The default player prefab must also be present in an assigned Network Prefabs List.", MessageType.Warning);
                }

                EditorGUILayout.Space();
                showAdvanced = EditorGUILayout.Foldout(showAdvanced, "Advanced Shard Settings", true);
                if (showAdvanced)
                {
                    using var indent = new EditorGUI.IndentLevelScope();
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("shardInboxBudgetMs"), new GUIContent("Shard Inbox Budget (ms)", "Soft per-frame limit on the Linux shard, independent of Tick Rate."));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("shardGhostHaloRadius"), new GUIContent("Shard Ghost Halo Radius", "Border overlap distance for shard-to-shard ghost replication. Zero disables border ghosts."));
                    var provider = serializedObject.FindProperty("backendProvider");
                    EditorGUILayout.PropertyField(provider, new GUIContent("Backend Override", "Leave empty to use AtlasNet unless Editor Loopback is enabled."));
                }
                showExperimental = EditorGUILayout.Foldout(showExperimental, "Experimental Physics", true);
                if (showExperimental)
                {
                    using var indent = new EditorGUI.IndentLevelScope();
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("delegatePhysicsContacts"), new GUIContent("Delegate Physics Contacts (Experimental)", "Simulate up to three contacting props with one driver. Requires a positive shard ghost halo."));
                    if (serializedObject.FindProperty("delegatePhysicsContacts").boolValue &&
                        serializedObject.FindProperty("shardGhostHaloRadius").floatValue <= 0)
                        EditorGUILayout.HelpBox("Set Shard Ghost Halo Radius above zero to enable cross-shard contacts.", MessageType.Warning);
                }

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Client Connection", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(serializedObject.FindProperty("autoConnectOnStartup"),
                    new GUIContent("Auto Connect on Startup", "Start a client automatically on browser builds or all clients. Choose Manual for a lobby or authentication flow."));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("useBrowserHostAddress"),
                    new GUIContent("Use Browser Host Address", "Use the page host for WebSocket connections. HTTP uses port 5921. HTTPS uses the page port and /atlasnet."));
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Editor Testing", EditorStyles.boldLabel);
                var loopback = serializedObject.FindProperty("editorLoopback");
                EditorGUILayout.PropertyField(loopback, new GUIContent("Editor Loopback", "Use one in-process host during Play Mode. Player builds ignore these settings."));
                if (loopback.boolValue && !loopback.hasMultipleDifferentValues)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("startLoopbackAutomatically"),
                            new GUIContent("Start Automatically", "Call StartHost in Start. Disable for a custom startup sequence."));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("loopbackApprovalTimeout"),
                            new GUIContent("Approval Timeout (s)", "Maximum wait for pending Editor Loopback approval."));
                    }
                }
            }
            serializedObject.ApplyModifiedProperties();

            if (!EditorApplication.isPlaying || targets.Length != 1) return;
            var manager = (NetworkManager)target;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Runtime", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.TextField("Role", manager.IsWorker ? "Worker" : manager.IsHost ? "Host" : manager.IsServer ? "Server" : manager.IsClient ? "Client" : "Stopped");
                EditorGUILayout.LongField("Network Tick", manager.Tick);
                EditorGUILayout.IntField("Tracked Entity IDs", manager.TrackedEntityCount);
                EditorGUILayout.IntField("Local Unity Replicas", manager.SpawnedCount);
                EditorGUILayout.IntField("Remote Clients", manager.RemoteClientCount);
                EditorGUILayout.TextField("Local Worker ID", manager.LocalWorkerId.ToString());
                EditorGUILayout.IntField("Workers", manager.WorkerCount);
                EditorGUILayout.IntField("Simulating Here", manager.LocalAuthorityCount);
                EditorGUILayout.IntField("Ghosts", manager.GhostCount);
                EditorGUILayout.IntField("Pending Handoffs", manager.PendingHandoffCount);
            }
            if (manager.IsRunning)
            {
                if (GUILayout.Button("Stop")) manager.Stop();
            }
            else
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (manager.UsesEditorLoopback)
                    {
                        if (GUILayout.Button("Start Host")) manager.StartHost();
                    }
                    else
                    {
                        if (GUILayout.Button("Join as Client")) manager.StartClient();
                    }
                }
            }
        }

        private static bool IsRegistered(NetworkObject player, SerializedProperty lists)
        {
            for (int i = 0; i < lists.arraySize; i++)
            {
                var list = lists.GetArrayElementAtIndex(i).objectReferenceValue as NetworkPrefabsList;
                if (list == null) continue;
                foreach (var prefab in list.Prefabs)
                    if (prefab == player) return true;
            }
            return false;
        }
    }

    [CustomEditor(typeof(NetworkObject))]
    [CanEditMultipleObjects]
    internal sealed class NetworkObjectEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("synchronizeTransform"));
            serializedObject.ApplyModifiedProperties();
            if (targets.Length != 1)
            {
                EditorGUILayout.HelpBox("Prefab identity is generated separately for each prefab asset.", MessageType.Info);
                return;
            }
            var networkObject = (NetworkObject)target;
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.TextField(new GUIContent("Prefab ID", "Generated from the prefab asset's Unity identity; distinct from Entity ID."),
                    string.IsNullOrWhiteSpace(networkObject.PrefabId) ? "Not a saved prefab asset" : networkObject.PrefabId);
            if (string.IsNullOrWhiteSpace(networkObject.PrefabId))
                EditorGUILayout.HelpBox("Save this as a prefab asset before adding it to a Network Prefabs List.", MessageType.Info);
            if (!EditorApplication.isPlaying) return;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Runtime", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.Toggle("Is Spawned", networkObject.IsSpawned);
                EditorGUILayout.TextField("Entity ID", networkObject.IsSpawned ? networkObject.EntityId.ToString() : "â€”");
                EditorGUILayout.TextField("Owner Session", networkObject.IsSpawned ? networkObject.OwnerSession.ToString() : "â€”");
                EditorGUILayout.TextField("Simulation Worker", networkObject.IsSpawned ? networkObject.SimulationWorker.ToString() : "â€”");
                EditorGUILayout.LongField("Authority Epoch", networkObject.IsSpawned ? networkObject.AuthorityEpoch : 0);
                EditorGUILayout.Toggle("Is Player Object", networkObject.IsPlayerObject);
                EditorGUILayout.Toggle("Is Local Player", networkObject.IsLocalPlayer);
                EditorGUILayout.Toggle("Is Owner", networkObject.IsOwner);
                EditorGUILayout.Toggle("Is Owned By Server", networkObject.IsOwnedByServer);
                EditorGUILayout.Toggle("Is Ghost", networkObject.IsGhost);
                EditorGUILayout.Toggle("Has Simulation Authority", networkObject.HasAuthority);
                EditorGUILayout.ObjectField("Network Manager", networkObject.Manager, typeof(NetworkManager), true);
            }
        }
    }

    [CustomEditor(typeof(NetworkTransform))]
    [CanEditMultipleObjects]
    internal sealed class NetworkTransformEditor : UnityEditor.Editor
    {
        private bool showAdvanced;

        private void AxisRow(SerializedProperty enabled, string name, string label)
        {
            var axes = serializedObject.FindProperty(name);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PropertyField(enabled, new GUIContent(label, enabled.tooltip));
                using (new EditorGUI.DisabledScope(!AnyEnabled(enabled)))
                {
                    foreach (string axis in new[] { "x", "y", "z" })
                    {
                        GUILayout.Label(axis.ToUpperInvariant(), GUILayout.Width(13));
                        EditorGUILayout.PropertyField(axes.FindPropertyRelative(axis), GUIContent.none, GUILayout.Width(18));
                    }
                }
            }
        }

        private void Field(string name, string label)
        {
            var property = serializedObject.FindProperty(name);
            EditorGUILayout.PropertyField(property, new GUIContent(label, property.tooltip));
        }

        private static void Heading(string label)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var targetTransform = serializedObject.FindProperty("target");
            var syncPosition = serializedObject.FindProperty("syncPosition");
            var syncRotation = serializedObject.FindProperty("syncRotation");
            var syncScale = serializedObject.FindProperty("syncScale");

            using (new EditorGUI.DisabledGroupScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                EditorGUILayout.PropertyField(targetTransform);
                Heading("Axis to Synchronize");
                AxisRow(syncPosition, "positionAxes", "Position");
                AxisRow(syncRotation, "rotationAxes", "Rotation");
                AxisRow(syncScale, "scaleAxes", "Scale");

                Heading("Authority");
                if (AnyEnabled(syncPosition)) Field("positionWriter", "Position");
                if (AnyEnabled(syncRotation)) Field("rotationWriter", "Rotation");
                if (AnyEnabled(syncScale)) Field("scaleWriter", "Scale");

                Heading("Thresholds");
                if (AnyEnabled(syncPosition)) Field("positionThreshold", "Position");
                if (AnyEnabled(syncRotation)) Field("rotationThreshold", "Rotation (Degrees)");
                if (AnyEnabled(syncScale)) Field("scaleThreshold", "Scale");

                Heading("Configurations");
                Field("useUnreliableDeltas", "Use Unreliable Deltas");
                Field("inLocalSpace", "In Local Space");
                Field("interpolate", "Interpolate");
                bool interpolate = AnyEnabled(serializedObject.FindProperty("interpolate"));
                if (interpolate && AnyEnabled(syncPosition)) Field("usePositionSlerp", "Slerp Position");

                showAdvanced = EditorGUILayout.Foldout(showAdvanced, "Advanced", true);
                if (showAdvanced)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        Field("sendIntervalTicks", "Send Interval (Ticks)");
                        Field("compactDeltas", "Compact Deltas");
                        if (AnyEnabled(syncRotation)) Field("useQuaternionCompression", "Use Quaternion Compression");
                        if (AnyEnabled(syncPosition) || AnyEnabled(syncScale))
                            Field("useHalfFloatPrecision", "Use Half Float Precision");
                        if (interpolate)
                        {
                            Field("interpolateOwner", "Interpolate Owner");
                            Field("interpolationBufferTicks", "Interpolation Buffer (Ticks)");
                            if (AnyEnabled(syncPosition))
                            {
                                Field("snapOnLargeMove", "Snap on Large Move");
                                if (AnyEnabled(serializedObject.FindProperty("snapOnLargeMove")))
                                    Field("snapDistance", "Snap Distance");
                            }
                        }
                    }
                }
            }

            serializedObject.ApplyModifiedProperties();

            if (!serializedObject.isEditingMultipleObjects)
            {
                var syncedTransform = targetTransform.objectReferenceValue as Transform;
                if (syncedTransform == null) syncedTransform = ((NetworkTransform)target).transform;
                if (syncedTransform.TryGetComponent<PredictedBehaviour>(out _))
                    EditorGUILayout.HelpBox("Prediction already synchronizes this transform. Remove NetworkTransform or choose a different target.", MessageType.Warning);
            }
        }

        private static bool AnyEnabled(SerializedProperty property) => property.boolValue || property.hasMultipleDifferentValues;
    }

    [CustomEditor(typeof(PredictedBehaviour), true)]
    [CanEditMultipleObjects]
    internal sealed class PredictedBehaviourEditor : UnityEditor.Editor
    {
        private bool showAdvanced;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            if (target is PredictedCharacterController)
                EditorGUILayout.LabelField("Movement", EditorStyles.boldLabel);

            DrawPropertiesExcluding(serializedObject, "m_Script", "visualRoot", "smoothLocalVisuals",
                "correctionSnapDistance", "snapshotIntervalTicks", "interpolateSpectators",
                "spectatorBufferTicks", "snapSpectatorsOnLargeMove", "spectatorSnapDistance");

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Prediction", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                var visualRoot = Draw("visualRoot", "Visual Root");
                SerializedProperty smoothOwner;
                using (new EditorGUI.DisabledScope(!visualRoot.hasMultipleDifferentValues && visualRoot.objectReferenceValue == null))
                    smoothOwner = Draw("smoothLocalVisuals", "Smooth Owner Visuals");
                var interpolate = Draw("interpolateSpectators", "Interpolate Remote Copies");

                showAdvanced = EditorGUILayout.Foldout(showAdvanced, "Advanced", true);
                if (showAdvanced)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        Draw("snapshotIntervalTicks", "State Send Interval (Ticks)");
                        if (AnyEnabled(smoothOwner))
                            Draw("correctionSnapDistance", "Owner Correction Snap Distance");
                        if (AnyEnabled(interpolate))
                        {
                            Draw("spectatorBufferTicks", "Interpolation Buffer (Ticks)");
                            if (AnyEnabled(Draw("snapSpectatorsOnLargeMove", "Snap on Large Movement")))
                                Draw("spectatorSnapDistance", "Snap Distance");
                        }
                    }
                }
            }

            serializedObject.ApplyModifiedProperties();
            EditorGUILayout.HelpBox("The owner predicts movement. The server simulates and confirms it.", MessageType.Info);

            if (serializedObject.isEditingMultipleObjects) return;

            var controller = (PredictedBehaviour)target;
            if (controller.VisualRoot != null && controller.VisualRoot.parent != controller.transform)
                EditorGUILayout.HelpBox("Assign a direct child as the Visual Root.", MessageType.Warning);

            foreach (var networkTransform in controller.GetComponents<NetworkTransform>())
            {
                var settings = new SerializedObject(networkTransform);
                var poseTarget = settings.FindProperty("target").objectReferenceValue;
                if (poseTarget == null || poseTarget == controller.transform)
                {
                    EditorGUILayout.HelpBox("Prediction already synchronizes this root. Remove NetworkTransform or assign a different target.", MessageType.Warning);
                    break;
                }
            }
        }

        private SerializedProperty Draw(string name, string label)
        {
            var property = serializedObject.FindProperty(name);
            EditorGUILayout.PropertyField(property, new GUIContent(label, property.tooltip), false);
            return property;
        }

        private static bool AnyEnabled(SerializedProperty property) => property.boolValue || property.hasMultipleDifferentValues;
    }

    [CustomEditor(typeof(NetworkRigidbody))]
    [CanEditMultipleObjects]
    internal sealed class NetworkRigidbodyEditor : UnityEditor.Editor
    {
        private bool showAdvanced;

        public override void OnInspectorGUI()
        {
            if (targets.Length == 1)
                DrawPoseSetup((NetworkRigidbody)target);

            serializedObject.Update();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("autoUpdateKinematicState"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("autoSetKinematicOnDespawn"));
            showAdvanced = EditorGUILayout.Foldout(showAdvanced, "Advanced", true);
            if (showAdvanced)
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("maxRemotePushSpeed"));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("maxRemotePushForce"));
                }
            }
            serializedObject.ApplyModifiedProperties();
        }

        private static void DrawPoseSetup(NetworkRigidbody body)
        {
            var networkTransform = body.GetComponent<NetworkTransform>();
            if (networkTransform == null || body.GetComponent<Rigidbody>() == null || body.GetComponent<NetworkObject>() == null)
            {
                EditorGUILayout.HelpBox("Add a Rigidbody, NetworkObject, and NetworkTransform to this GameObject.", MessageType.Warning);
                return;
            }

            var settings = new SerializedObject(networkTransform);
            var poseTarget = settings.FindProperty("target");
            var syncPosition = settings.FindProperty("syncPosition");
            var syncRotation = settings.FindProperty("syncRotation");
            var positionWriter = settings.FindProperty("positionWriter");
            var rotationWriter = settings.FindProperty("rotationWriter");
            if (syncPosition.boolValue && syncRotation.boolValue &&
                positionWriter.intValue == rotationWriter.intValue &&
                (poseTarget.objectReferenceValue == null || poseTarget.objectReferenceValue == body.transform))
            {
                EditorGUILayout.LabelField("Physics Authority", ((TransformWriter)positionWriter.intValue).ToString());
                return;
            }

            EditorGUILayout.HelpBox("Sync this GameObject's position and rotation with the same writer in NetworkTransform.", MessageType.Warning);
            using (new EditorGUI.DisabledGroupScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (!GUILayout.Button("Configure NetworkTransform for Rigidbody")) return;

                poseTarget.objectReferenceValue = null;
                syncPosition.boolValue = true;
                syncRotation.boolValue = true;
                rotationWriter.intValue = positionWriter.intValue;
                settings.ApplyModifiedProperties();
            }
        }
    }

    [CustomEditor(typeof(NetworkAnimator))]
    [CanEditMultipleObjects]
    internal sealed class NetworkAnimatorEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var animator = serializedObject.FindProperty("animator");
            EditorGUILayout.PropertyField(animator, new GUIContent("Animator"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("writer"), new GUIContent("Authority Mode"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("sendIntervalTicks"), new GUIContent("Send Interval (Ticks)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("synchronizeLayerWeights"));
            if (!serializedObject.isEditingMultipleObjects)
                DrawParameters(animator.objectReferenceValue as Animator ?? ((NetworkAnimator)target).GetComponentInChildren<Animator>(true));
            serializedObject.ApplyModifiedProperties();
            if (!serializedObject.isEditingMultipleObjects && animator.objectReferenceValue == null)
                EditorGUILayout.HelpBox("Assign an Animator, or AtlasNet will search children when this object spawns.", MessageType.Info);
            EditorGUILayout.HelpBox("Use NetworkAnimator.SetTrigger and ResetTrigger for network triggers. Unchecked and curve-driven parameters stay local. Layer states still synchronize.", MessageType.None);
        }

        private void DrawParameters(Animator animator)
        {
            var runtime = animator ? animator.runtimeAnimatorController : null;
            while (runtime is AnimatorOverrideController overrides) runtime = overrides.runtimeAnimatorController;
            var excluded = serializedObject.FindProperty("excludedParameters");
            if (!(runtime is UnityEditor.Animations.AnimatorController controller))
            {
                EditorGUILayout.PropertyField(excluded, true);
                return;
            }

            EditorGUILayout.LabelField("Parameters to Synchronize", EditorStyles.boldLabel);
            foreach (var parameter in controller.parameters)
            {
                int index = excluded.arraySize;
                for (int i = 0; i < excluded.arraySize; i++)
                    if (excluded.GetArrayElementAtIndex(i).stringValue == parameter.name) { index = i; break; }
                bool included = index == excluded.arraySize;
                if (EditorGUILayout.ToggleLeft($"{parameter.name} ({parameter.type})", included) == included) continue;
                if (included)
                {
                    excluded.arraySize++;
                    excluded.GetArrayElementAtIndex(index).stringValue = parameter.name;
                }
                else excluded.DeleteArrayElementAtIndex(index);
            }
        }
    }

    [CustomEditor(typeof(NetworkPrefabsList))]
    [CanEditMultipleObjects]
    internal sealed class NetworkPrefabsListEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("prefabs"), new GUIContent("Network Prefabs"), true);
            serializedObject.ApplyModifiedProperties();
            if (serializedObject.isEditingMultipleObjects) return;
            var list = (NetworkPrefabsList)target;
            var ids = new HashSet<string>();
            for (int i = 0; i < list.Prefabs.Count; i++)
            {
                var prefab = list.Prefabs[i];
                if (prefab == null)
                    EditorGUILayout.HelpBox($"Entry {i} is missing a NetworkObject prefab.", MessageType.Warning);
                else if (string.IsNullOrWhiteSpace(prefab.PrefabId))
                    EditorGUILayout.HelpBox($"{prefab.name} has no generated Prefab ID. Reimport or resave its prefab asset.", MessageType.Warning);
                else if (!ids.Add(prefab.PrefabId))
                    EditorGUILayout.HelpBox($"Duplicate Prefab ID '{prefab.PrefabId}'. Each registered prefab needs a unique ID.", MessageType.Warning);
            }
        }
    }

    [CustomPropertyDrawer(typeof(NetworkVariable<>))]
    internal sealed class NetworkVariablePropertyDrawer : PropertyDrawer
    {
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            var value = property.FindPropertyRelative("value");
            return value != null ? EditorGUI.GetPropertyHeight(value, label, true) : EditorGUIUtility.singleLineHeight;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var readPerm = property.FindPropertyRelative("readPermission");
            var writePerm = property.FindPropertyRelative("writePermission");
            string permTooltip = readPerm != null && writePerm != null
                ? $"NetworkVariable (Read: {(NetworkVariableReadPermission)readPerm.enumValueIndex}, Write: {(NetworkVariableWritePermission)writePerm.enumValueIndex})"
                : "NetworkVariable";
            var content = new GUIContent(label.text, string.IsNullOrEmpty(label.tooltip) ? permTooltip : label.tooltip + "\n" + permTooltip);
            var value = property.FindPropertyRelative("value");
            if (value == null)
            {
                EditorGUI.LabelField(position, content, new GUIContent("Not Inspector-serializable"));
                return;
            }
            using (new EditorGUI.DisabledScope(EditorApplication.isPlaying))
                EditorGUI.PropertyField(position, value, content, true);
        }
    }
}
