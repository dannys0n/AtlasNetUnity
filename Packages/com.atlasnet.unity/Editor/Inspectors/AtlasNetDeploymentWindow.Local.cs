using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace AtlasNet.Editor
{
    public sealed partial class AtlasNetDeploymentWindow
    {
        const string Loopback = "127.0.0.1";
        static string LanMarker => Path.Combine(LocalDirectory, "lan.txt");
        static string activeHost = Loopback;
        static string LocalUrl => $"http://{activeHost}:8094/";
        Toggle exposeLan;
        DropdownField adapter;
        HelpBox lanWarning;
        Image localQr;
        Button copyWeb, copyUdp;
        readonly Dictionary<string, (string host, string subnet)> networks = new();

        void AddLanOptions()
        {
            exposeLan = new Toggle("Expose to LAN");
            localCluster.Add(exposeLan);
            var row = Row(localCluster);
            adapter = new DropdownField("LAN address");
            adapter.style.flexGrow = 1;
            row.Add(adapter);
            ActionButton(row, "Refresh", RefreshAdapters);
            lanWarning = new HelpBox("", HelpBoxMessageType.Warning);
            localCluster.Add(lanWarning);
            exposeLan.RegisterValueChangedCallback(e =>
            {
                row.style.display = e.newValue ? DisplayStyle.Flex : DisplayStyle.None;
                if (e.newValue) RefreshAdapters();
                Refresh();
            });
            row.style.display = DisplayStyle.None;
            adapter.RegisterValueChangedCallback(_ => Refresh());
            if (Application.platform != RuntimePlatform.WindowsEditor)
            {
                exposeLan.SetEnabled(false);
                exposeLan.tooltip = "Automatic LAN firewall management requires Windows.";
            }
        }

        void RefreshAdapters()
        {
            networks.Clear();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var entry in nic.GetIPProperties().UnicastAddresses)
                {
                    if (entry.Address.AddressFamily != AddressFamily.InterNetwork || entry.IPv4Mask == null) continue;
                    var bytes = entry.Address.GetAddressBytes();
                    if (bytes[0] == 169 && bytes[1] == 254) continue;
                    var mask = entry.IPv4Mask.GetAddressBytes();
                    int prefix = 0;
                    for (int i = 0; i < bytes.Length; i++)
                    {
                        bytes[i] &= mask[i];
                        for (int bits = mask[i]; bits > 0; bits >>= 1) prefix += bits & 1;
                    }
                    if (prefix == 0 || prefix == 32) continue;
                    string host = entry.Address.ToString();
                    networks[$"{nic.Name}  ({host})"] = (host, $"{new IPAddress(bytes)}/{prefix}");
                }
            }
            var choices = new List<string>(networks.Keys);
            string previous = adapter.value;
            adapter.choices = choices;
            adapter.SetValueWithoutNotify(choices.Contains(previous) ? previous : choices.Count == 1 ? choices[0] : "");
            Refresh();
        }

        string Warning(string host, string subnet) =>
            $"Start / Restart opens Windows Firewall on {host} to devices on {subnet} for UDP 5919 and TCP 5921" +
            (serveWeb.value ? " and 8094 (HTTP)" : "") +
            ". This applies to all firewall profiles on this adapter. Use only on a trusted network. Approve the administrator prompt. Stop removes the rules. Closing Unity does not.";

        static void ReadHost()
        {
            activeHost = Loopback;
            SessionState.EraseString("AtlasNet.Local.LanAddress");
            if (!File.Exists(LanMarker)) return;
            if (IPAddress.TryParse(File.ReadAllText(LanMarker).Trim(), out var ip)) activeHost = ip.ToString();
            if (activeHost != Loopback) SessionState.SetString("AtlasNet.Local.LanAddress", activeHost);
        }

        static readonly string[] Heuristics = { "atlasnet.kmeans2d", "atlasnet.kdtree2d", "atlasnet.uniformgrid2d", "atlasnet.quadtree2d" };
        static readonly string[] Binaries = { "AtlasNetNode", "AtlasNetShardWorker", "AtlasNetSteamNetSock.so", "AtlasNetUnityShard.so", "libAtlasNetModule.so" };
        static string LocalDirectory => Path.Combine(Project, "Library", "AtlasNetLocal");
        static string ComposeProject => "atlasnet-" + Hash128.Compute(Project).ToString().Substring(0, 12);
        static string Compose => "compose -p " + ComposeProject + " -f compose.yaml ";
        static bool localReady, webRunning, startingWeb, gatewayRunning;
        static bool linuxEngine, composeAvailable;
        Label clusterStatus;
        static string pendingLocal;
        bool localSelected;
        Button localTab, cloudTab, startLocal, connectLocal, openLocal, watch;
        Foldout cloudSetup, localSetup, localCluster;
        Label localStatus;
        TextField localRuntime, runtimeImage;
        Toggle serveWeb;
        IntegerField shards;
        DropdownField heuristic;
        Process watcher;
        readonly ConcurrentQueue<string> localLines = new();

        void AddTargetTabs()
        {
            var tabs = Row(inputs);
            localTab = ActionButton(tabs, "Local", () => SelectTarget(true));
            cloudTab = ActionButton(tabs, "Cloud", () => SelectTarget(false));
            localTab.style.flexGrow = cloudTab.style.flexGrow = 1;
        }

        void SelectTarget(bool local)
        {
            localSelected = local;
            EditorPrefs.SetBool(Preferences + "LocalTab", local);
            localTab.EnableInClassList("primary", local);
            cloudTab.EnableInClassList("primary", !local);
            foreach (var section in new[] { cloudSetup, packageStep, terraformStep, startStep, deployStep, teardownStep })
                section.style.display = local ? DisplayStyle.None : DisplayStyle.Flex;
            localSetup.style.display = localCluster.style.display = local ? DisplayStyle.Flex : DisplayStyle.None;
            if (!local) StopWatching();
            Refresh();
        }

        void AddLocalRequirements()
        {
            var row = Row(localSetup);
            ActionButton(row, "Validate Docker", () => LocalCommand("Local check", "info --format {{.OSType}}"));
            Help(row, "Requires a Linux Docker engine and Compose 2.17+ with BuildKit. No AWS login is needed.");
            localStatus = StepStatus(row);
            string build = Path.GetFullPath(Path.Combine(Project, "..", "AtlasNet", "build"));
            localRuntime = Folder(localSetup, "Linux AtlasNet binaries", "LocalRuntime",
                File.Exists(Path.Combine(build, "AtlasNetNode")) ? build : Path.Combine(build, "unity-linux-runtime"));
            runtimeImage = Text(localSetup, "Runtime image (optional)", "LocalImage", "");
            runtimeImage.tooltip = "An AtlasNet Linux x64 base image with /opt/atlasnet/AtlasNetNode as entrypoint and matching modules. Overrides the binaries folder.";
            runtimeImage.RegisterValueChangedCallback(e => localRuntime.parent.SetEnabled(string.IsNullOrWhiteSpace(e.newValue)));
            localRuntime.parent.SetEnabled(string.IsNullOrWhiteSpace(runtimeImage.value));
        }

        void AddLocalCluster()
        {
            shards = new IntegerField("Shards per node") { value = EditorPrefs.GetInt(Preferences + "Shards", 4), isDelayed = true };
            shards.tooltip = "One local node. AtlasNet may use fewer regions when there are fewer spatial entities.";
            shards.RegisterValueChangedCallback(e =>
            {
                int count = Mathf.Clamp(e.newValue, 1, 64);
                shards.SetValueWithoutNotify(count);
                EditorPrefs.SetInt(Preferences + "Shards", count);
            });
            localCluster.Add(shards);
            heuristic = new DropdownField("Partition heuristic", new System.Collections.Generic.List<string>(Heuristics),
                Mathf.Clamp(EditorPrefs.GetInt(Preferences + "Heuristic", 0), 0, Heuristics.Length - 1));
            heuristic.RegisterValueChangedCallback(_ => EditorPrefs.SetInt(Preferences + "Heuristic", heuristic.index));
            localCluster.Add(heuristic);
            serveWeb = new Toggle("Serve Web client") { value = EditorPrefs.GetBool(Preferences + "ServeLocalWeb", WebBuildReady()) };
            serveWeb.RegisterValueChangedCallback(e => { EditorPrefs.SetBool(Preferences + "ServeLocalWeb", e.newValue); Refresh(); });
            localCluster.Add(serveWeb);
            ReadHost();
            AddLanOptions();
            clusterStatus = StepStatus(localCluster);
            var actions = Row(localCluster);
            startLocal = ActionButton(actions, "Start / Restart", StartLocalCluster);
            startLocal.AddToClassList("primary");
            Help(actions, "Rebuilds and recreates this project's local stack. Existing players disconnect and the temporary world resets.");
            ActionButton(actions, "Status", () => LocalCommand("Local status", Compose + StatusArgs));
            ActionButton(actions, "Stop", () => LocalCommand("Local stop", Compose + "down --remove-orphans --volumes"));
            watch = ActionButton(actions, "Live logs", ToggleLogs);
            var connections = Row(localCluster);
            connectLocal = ActionButton(connections, "Connect Editor", ConnectEditor);
            openLocal = ActionButton(connections, "Open browser", () => Application.OpenURL(LocalUrl));
            copyUdp = ActionButton(connections, "Copy UDP address", () => EditorGUIUtility.systemCopyBuffer = activeHost + ":5919");
            copyWeb = ActionButton(localCluster, "Copy Web link", () => EditorGUIUtility.systemCopyBuffer = LocalUrl);
            localQr = new Image { name = "join-qr", scaleMode = ScaleMode.ScaleToFit, tooltip = "Scan on the same network." };
            localCluster.Add(localQr);
        }

        void RefreshLocal(bool server, bool web)
        {
            bool artifacts = server && (!serveWeb.value || web);
            localStatus.text = !linuxEngine || !composeAvailable ? "Validate Docker and Compose" :
                !server ? "Build Linux server" : !artifacts ? "Build Web or disable serving" : "Requirements met";
            bool selected = networks.TryGetValue(adapter.value ?? "", out var lan);
            lanWarning.style.display = exposeLan.value || activeHost != Loopback || File.Exists(LanMarker) ? DisplayStyle.Flex : DisplayStyle.None;
            lanWarning.text = !exposeLan.value
                ? "LAN firewall rules may still be active" + (activeHost == Loopback ? "" : " on " + activeHost) +
                  ". Use Stop or restart with LAN off to remove them."
                : selected ? Warning(lan.host, lan.subnet) : "Select the trusted adapter whose address will be opened in Windows Firewall.";
            copyWeb.SetEnabled(webRunning);
            copyUdp.SetEnabled(localReady);
            clusterStatus.text = localReady ? $"Running on {activeHost}:5919" + (webRunning ? "    " + LocalUrl : "    Native only") :
                "Use Status to check an existing local stack.";
            startLocal.SetEnabled(linuxEngine && composeAvailable && artifacts && (!exposeLan.value || selected));
            bool configured = File.Exists(Path.Combine(LocalDirectory, "compose.yaml"));
            watch.SetEnabled(configured);
            watch.text = watcher == null ? "Live logs" : "Stop logs";
            connectLocal.SetEnabled(localReady);
            openLocal.SetEnabled(webRunning);
        }

        void ConnectEditor()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var overrideScene = UnityEditor.SceneManagement.EditorSceneManager.playModeStartScene;
            int count = 0;
#if UNITY_6000_7_OR_NEWER
            var managers = UnityEngine.Object.FindObjectsByType<NetworkManager>();
#else
            var managers = UnityEngine.Object.FindObjectsByType<NetworkManager>(FindObjectsSortMode.None);
#endif
            foreach (var manager in managers)
                if (manager.isActiveAndEnabled) count++;
            if (count != 1 || (overrideScene && AssetDatabase.GetAssetPath(overrideScene) != UnityEngine.SceneManagement.SceneManager.GetActiveScene().path))
            {
                Append("Open a scene with one active NetworkManager and clear any conflicting Play Mode start scene override.");
                Refresh();
                return;
            }
            SessionState.SetBool("AtlasNet.Local.ConnectEditor", true);
            EditorApplication.EnterPlaymode();
        }

        void StartLocalCluster()
        {
            try
            {
                string host = Loopback, subnet = null;
                if (exposeLan.value)
                {
                    string selection = adapter.value;
                    RefreshAdapters();
                    if (!networks.TryGetValue(selection ?? "", out var lan)) throw new InvalidOperationException("Choose an active LAN address.");
                    (host, subnet) = lan;
                    if (!EditorUtility.DisplayDialog("Open Windows Firewall for LAN play?", Warning(host, subnet), "Open and start", "Cancel")) return;
                }
                GenerateLocalStack(Output, localRuntime.value, runtimeImage.value.Trim(), shards.value, heuristic.value, serveWeb.value, host);
                startingWeb = serveWeb.value;
                LocalCommand("Local start", Compose + "up -d --build --force-recreate --remove-orphans --wait --wait-timeout 100", host, subnet);
            }
            catch (Exception ex) { failed = true; result = "Local setup failed"; Append(ex.Message); Refresh(); }
        }

        static void GenerateLocalStack(string output, string binaries, string image, int count, string mode, bool web, string host = Loopback)
        {
            if (count < 1 || count > 64 || Array.IndexOf(Heuristics, mode) < 0)
                throw new ArgumentException("Choose a supported shard count and heuristic.");
            string server = Path.Combine(output, "linux");
            string site = Path.Combine(output, "web");
            if (!File.Exists(Path.Combine(server, "AtlasNetServer.x86_64")) || !Directory.Exists(Path.Combine(server, "AtlasNetServer_Data")))
                throw new FileNotFoundException("Build the Linux dedicated server first.");
            if (web && !File.Exists(Path.Combine(site, "index.html"))) throw new FileNotFoundException("Build the Web client first.");
            if (image.Length == 0)
            {
                if (!Path.IsPathRooted(binaries)) throw new ArgumentException("Choose the Linux AtlasNet binaries folder.");
                foreach (string file in Binaries)
                    if (!File.Exists(Path.Combine(binaries, file))) throw new FileNotFoundException("Missing runtime file: " + file);
            }
            else if (!Regex.IsMatch(image, @"\A[a-zA-Z0-9][a-zA-Z0-9._/@:-]*\z"))
                throw new ArgumentException("Enter a Docker image name with an optional tag or digest.");
            Directory.CreateDirectory(LocalDirectory);
            string Template(string file) => File.ReadAllText(Path.Combine(BundledDeployment, "local", file)).Replace("\r\n", "\n");
            void Write(string file, string contents) => File.WriteAllText(Path.Combine(LocalDirectory, file), contents, new UTF8Encoding(false));
            string PathValue(string path) => Path.GetFullPath(path).Replace('\\', '/').Replace("'", "''").Replace("$", "$$");
            string compose = Template("compose.yaml");
            if (web) compose += Template("web.yaml");
            if (host != Loopback)
            {
                if (!IPAddress.TryParse(host, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
                    throw new ArgumentException("Choose a LAN IPv4 address.");
                compose = Regex.Replace(compose, @"""127\.0\.0\.1:([0-9:]+(?:/udp)?)""", m => m.Value + ", \"" + host + ":" + m.Groups[1].Value + "\"");
            }
            string stage = image.Length == 0 ? Template("Dockerfile") : "FROM " + image + "\n";
            if (image.Length != 0) compose = compose.Replace("        binaries: '@RUNTIME@'\n", "");
            else compose = compose.Replace("@RUNTIME@", PathValue(binaries));
            Write("Dockerfile", stage + Template("player.Dockerfile"));
            Write("node.yaml", Template("node.yaml").Replace("@COUNT@", count.ToString()));
            Write("cluster.yaml", Template("cluster.yaml").Replace("@COUNT@", count.ToString()).Replace("@HEURISTIC@", mode));
            Write("WebSocket.Dockerfile", File.ReadAllText(Path.Combine(BundledDeployment, "compose", "WebSocket.Dockerfile")));
            Write("serve-web.py", Template("serve-web.py"));
            Write("compose.yaml", compose.Replace("@SERVER@", PathValue(server)).Replace("@WEB@", PathValue(site)));
        }

        static Process LocalProcess(string args, ConcurrentQueue<string> queue, string executable = "docker")
        {
            var proc = new Process { StartInfo = new ProcessStartInfo(executable, args)
            {
                WorkingDirectory = LocalDirectory, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            }};
            proc.OutputDataReceived += (_, e) => { if (e.Data != null) queue.Enqueue(e.Data); };
            proc.ErrorDataReceived += (_, e) => { if (e.Data != null) queue.Enqueue(e.Data); };
            try
            {
                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                return proc;
            }
            catch { proc.Dispose(); throw; }
        }

        void LocalCommand(string action, string args, string host = Loopback, string subnet = null)
        {
            if (operation != null) return;
            try
            {
                StopWatching();
                Directory.CreateDirectory(LocalDirectory);
                if (action != "Local check" && action != "Local compose" && !File.Exists(Path.Combine(LocalDirectory, "compose.yaml")))
                    throw new FileNotFoundException("Start a local cluster in this project first.");
                if (action == "Local check") linuxEngine = composeAvailable = false;
                if (action == "Local start" || action == "Local stop" || action == "Local status")
                    localReady = webRunning = gatewayRunning = false;
                Append("> docker " + args);
                if ((action == "Local start" || action == "Local stop") && (host != Loopback || File.Exists(LanMarker)))
                {
                    string script = Path.Combine(BundledDeployment, "local", "local-lan.ps1");
                    string mode = action == "Local start" ? "Start" : "Stop";
                    string command = $"-NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File \"{script}\" -Action {mode} -Project {ComposeProject}";
                    if (host != Loopback) command += $" -Address {host} -Subnet {subnet}" + (startingWeb ? " -Web" : "");
                    operation = LocalProcess(command, Lines, FindPowerShell());
                }
                else operation = LocalProcess(args, Lines);
                running = action;
            }
            catch (Exception ex) { failed = true; result = "Docker unavailable"; Append(ex.Message); }
            Refresh();
        }

        static void ReadLocalOutput(string line)
        {
            if (running == "Local check" && line.Trim() == "linux") linuxEngine = true;
            if (running == "Local compose" && Version.TryParse(line.Trim().TrimStart('v').Split('-')[0], out var version))
                composeAvailable = version >= new Version(2, 17);
            if (running != "Local status") return;
            if (line.StartsWith("atlasnet running healthy")) localReady = true;
            if (line.StartsWith("websocket running")) gatewayRunning = true;
            if (line.StartsWith("web running")) webRunning = true;
        }

        const string StatusArgs = "ps --all --format \"{{.Service}} {{.State}} {{.Health}}\"";

        void FinishLocal(string action, int code)
        {
            if (action == "Local start" || action == "Local stop" || action == "Local status")
            {
                ReadHost();
                if (action == "Local stop" && code == 0)
                {
                    exposeLan.SetValueWithoutNotify(false);
                    adapter.parent.style.display = DisplayStyle.None;
                }
                if (code != 0 && File.Exists(LanMarker)) Append("LAN rules may remain. Retry Stop and approve the Windows prompt.");
            }
            if (code != 0)
            {
                if (action == "Local check" || action == "Local compose") linuxEngine = composeAvailable = false;
                return;
            }
            if (action == "Local check" && linuxEngine)
                pendingLocal = "Local compose";
            else if ((action == "Local check" && !linuxEngine) || (action == "Local compose" && !composeAvailable))
            {
                failed = true;
                result = "Use Linux containers and Docker Compose 2.17 or newer.";
                Append(result);
            }
            if (action == "Local status") webRunning &= gatewayRunning && localReady;
            if (action == "Local start")
            {
                localReady = true;
                webRunning = startingWeb;
                Append($"Native UDP {activeHost}:5919   WebSocket ws://{activeHost}:5921/");
                if (webRunning) Append("Web client " + LocalUrl);
            }
        }

        void ToggleLogs()
        {
            if (watcher != null) StopWatching();
            else
            {
                try { watcher = LocalProcess(Compose + "logs --no-color --tail 40 --follow", localLines); }
                catch (Exception ex) { Append(ex.Message); }
            }
            Refresh();
        }

        void PollLocalLogs()
        {
            if (watcher == null) return;
            bool changed = false;
            for (int i = 0; i < 200 && localLines.TryDequeue(out var line); i++) { Append(line); changed = true; }
            if (watcher.HasExited && localLines.IsEmpty) { StopWatching(); changed = true; }
            if (changed) Refresh();
        }

        void StopWatching()
        {
            if (watcher == null) return;
            try { if (!watcher.HasExited) watcher.Kill(); }
            catch (InvalidOperationException) { }
            finally { watcher.Dispose(); watcher = null; }
        }
    }
}
