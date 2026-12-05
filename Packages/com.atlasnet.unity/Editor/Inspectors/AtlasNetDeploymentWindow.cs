using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.ComponentModel;
using System.IO;
using System.Text;
using AtlasNet.Samples.Soccer.QrCodeGenerator;
using UnityEditor;
using UnityEditor.Build.Profile;
using UnityEditor.Build.Reporting;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace AtlasNet.Editor
{
    public sealed class AtlasNetDeploymentWindow : EditorWindow
    {
        private static readonly string Project = Path.GetDirectoryName(Application.dataPath);
        private static readonly string Output = Path.Combine(Project, "Builds", "AtlasNet Development");
        private static readonly string Preferences = "AtlasNet.Eks." + Project + ".";
        private static readonly ConcurrentQueue<string> Lines = new();
        private static Process operation;
        private static string running;
        private static string joinUrl, nativeAddress;
        private static string result;
        private static bool failed;
        private static readonly StringBuilder Transcript = new();

        private TextField integration, terraform, profile, cidr, runtime;
        private IntegerField workers;
        private ObjectField serverProfile, webProfile;
        private VisualElement inputs;
        private Foldout terraformStep, buildStep, packageStep, clusterStep, deployStep, clusterManagement;
        private DropdownField clusterMode;
        private Button applyClusterPlan, buildLinux, containerize;
        private Label awsStatus, terraformStatus, linuxStatus, buildStatus, dockerStatus, packageStatus, clusterStatus;
        private Image qrImage;
        private Texture2D qrTexture;
        private string renderedUrl;
        private ScrollView console;
        private Label log, commandStatus;
        private static bool awsReady, terraformReady, dockerReady, clusterReady, canStart, canStop, canPublish;
        private TextField connection, nativeConnection;
        private Button openJoin, copyJoin, copyNative;

        [MenuItem("Tools/AtlasNet/Development Deployment")]
        public static void Open()
        {
            var window = GetWindow<AtlasNetDeploymentWindow>();
            window.titleContent = new GUIContent("AtlasNet Deployment");
            window.minSize = new Vector2(570, 480);
        }

        public void CreateGUI()
        {
            rootVisualElement.Clear();
            var styles = AssetDatabase.LoadAssetAtPath<StyleSheet>(
                "Packages/com.atlasnet.unity/Editor/Inspectors/AtlasNetDeploymentWindow.uss");
            if (styles != null && !rootVisualElement.styleSheets.Contains(styles))
                rootVisualElement.styleSheets.Add(styles);
            rootVisualElement.AddToClassList("atlasnet-deployment");

            var scroll = new ScrollView { name = "workflow" };
            scroll.AddToClassList("workflow");
            rootVisualElement.Add(scroll);
            var banner = new VisualElement();
            banner.AddToClassList("banner");
            var title = new Label("ATLASNET");
            title.AddToClassList("banner-title");
            banner.Add(title);
            banner.Add(new Label("AWS EKS Deployment"));
            scroll.Add(banner);

            inputs = new VisualElement();
            scroll.Add(inputs);
            var setup = Step("1. Connect to AWS");
            var sibling = Path.GetFullPath(Path.Combine(Project, "..", "AtlasNet", "integrations", "UnityNative", "terraform"));
            integration = Folder(setup, "Integration tools", "Integration", Directory.Exists(sibling) ? sibling : "");
            profile = Text(setup, "AWS CLI profile", "Profile", "atlasnet-dev");
            var setupActions = Row(setup);
            ActionButton(setupActions, "Validate AWS", () => Run("CheckAws")).AddToClassList("primary");
            awsStatus = StepStatus(setupActions);

            terraformStep = Step("2. Validate Terraform");
            terraform = Folder(terraformStep, "Terraform configuration", "Terraform", integration.value);
            var terraformActions = Row(terraformStep);
            ActionButton(terraformActions, "Validate Terraform", () => Run("CheckTerraform"));
            terraformStatus = StepStatus(terraformActions);

            buildStep = Step("3. Build your game server");
            var linuxRequirements = Row(buildStep);
            linuxRequirements.Add(new Label("Linux Dedicated Server Build Support"));
            Help(linuxRequirements, "Required to build the headless Linux x64 server for AtlasNet. In Unity Hub, open Installs, choose Add modules for this Editor version, and select Linux Dedicated Server Build Support. Restart the Editor after installation.");
            ActionButton(linuxRequirements, "Install", InstallLinuxSupport).AddToClassList("requirement-action");
            linuxStatus = StepStatus(linuxRequirements);
            serverProfile = Profile(buildStep, "Linux Dedicated Server", "ServerProfile", "Native Soccer - Linux Server");
            webProfile = Profile(buildStep, "Web client", "WebProfile", "Native Soccer - Web Client");
            var buildActions = Row(buildStep);
            buildLinux = ActionButton(buildActions, "Build server", () => Build(serverProfile, true));
            ActionButton(buildActions, "Build Web client", () => Build(webProfile, false));
            Help(buildActions, "Build the Web client only if you want players to join from a browser. A server-only build supports native clients.");
            buildStatus = StepStatus(buildActions);

            packageStep = Step("4. Containerize your server");
            var dockerRequirements = Row(packageStep);
            dockerRequirements.Add(new Label("Docker installed and running"));
            Help(dockerRequirements, "Start Docker and use a Linux container engine. Validate checks that Unity can find the Docker CLI and reach its running engine.");
            ActionButton(dockerRequirements, "Validate", () => Run("CheckDocker")).AddToClassList("requirement-action");
            dockerStatus = StepStatus(dockerRequirements);
            runtime = Folder(packageStep, "Linux AtlasNet binaries", "Runtime", Path.GetFullPath(Path.Combine(sibling, "..", "..", "..", "build")));
            var packageActions = Row(packageStep);
            containerize = ActionButton(packageActions, "Containerize with Docker", () => Run("Package"));
            packageStatus = StepStatus(packageActions);

            clusterStep = Step("5. Connect to your EKS cluster");
            var clusterActions = Row(clusterStep);
            ActionButton(clusterActions, "Validate cluster", () => Run("ClusterStatus"));
            clusterStatus = StepStatus(clusterActions);
            var infrastructure = new Foldout { text = "Manage dev cluster", value = false };
            terraformStep.Add(infrastructure);
            cidr = Text(infrastructure, "Allowed admin IP (CIDR)", "Cidr", "");
            cidr.tooltip = "Your public IPv4 address followed by /32, such as 203.0.113.10/32. Required when starting or updating EKS access.";
            workers = new IntegerField("Worker count") { value = EditorPrefs.GetInt(Preferences + "Workers", 4) };
            workers.RegisterValueChangedCallback(e =>
            {
                EditorPrefs.SetInt(Preferences + "Workers", e.newValue);
                InvalidateClusterPlans();
            });
            infrastructure.Add(workers);
            clusterMode = new DropdownField("Cluster action", new System.Collections.Generic.List<string> { "Start or update", "Publish browser endpoint", "Stop" }, 0);
            clusterMode.RegisterValueChangedCallback(_ => Refresh());
            infrastructure.Add(clusterMode);
            var planActions = Row(infrastructure);
            applyClusterPlan = ActionButton(planActions, "Apply plan", ReviewClusterPlan);
            applyClusterPlan.AddToClassList("primary");
            Help(planActions,
                "Start or update\nterraform init\nterraform validate\nterraform plan -out=start.tfplan\n\n" +
                "Stop\nterraform init\nterraform validate\nterraform output -raw cluster_name\nterraform state list\nterraform plan -destroy -target=... -out=stop.tfplan\n\n" +
                "Publish browser endpoint\nterraform init and plan in the CloudFront configuration, using the running EKS load balancer.\n\n" +
                "Apply after review\nterraform show -json <plan>\nterraform apply <plan>");

            deployStep = Step("6. Deploy to EKS");
            var deployActions = Row(deployStep);
            ActionButton(deployActions, "Deploy build", () => Run("Deploy")).AddToClassList("primary");
            ActionButton(deployActions, "Refresh status", () => Run("Status"));
            Help(deployActions, "Browser builds require a published HTTPS endpoint. Set it up under Manage dev cluster. Native clients use the public UDP address directly.");
            nativeConnection = new TextField("Native UDP address") { isReadOnly = true };
            deployStep.Add(nativeConnection);
            copyNative = ActionButton(Row(deployStep), "Copy native address", () => EditorGUIUtility.systemCopyBuffer = nativeAddress);
            var join = Row(deployStep);
            join.AddToClassList("join");
            qrImage = new Image { name = "join-qr", scaleMode = ScaleMode.ScaleToFit, tooltip = "Scan to join in a browser." };
            join.Add(qrImage);
            var joinDetails = new VisualElement();
            joinDetails.style.flexGrow = 1;
            joinDetails.style.minWidth = 0;
            join.Add(joinDetails);
            connection = new TextField("Browser join link") { isReadOnly = true };
            joinDetails.Add(connection);
            var endpointActions = Row(joinDetails);
            copyJoin = ActionButton(endpointActions, "Copy join link", () => EditorGUIUtility.systemCopyBuffer = joinUrl);
            openJoin = ActionButton(endpointActions, "Open in browser", () => Application.OpenURL(joinUrl));

            var output = new VisualElement { name = "command-output" };
            output.AddToClassList("command-output");
            var outputHeader = Row(output);
            var outputTitle = new Label("Output");
            outputTitle.AddToClassList("output-title");
            outputHeader.Add(outputTitle);
            commandStatus = StepStatus(outputHeader);
            console = new ScrollView();
            console.AddToClassList("console");
            log = new Label { selection = { isSelectable = true } };
            log.AddToClassList("console-text");
            console.Add(log);
            output.Add(console);
            rootVisualElement.Add(output);

            infrastructure.SetEnabled(false);
            clusterManagement = infrastructure;
            foreach (var field in new[] { integration, profile })
                field.RegisterValueChangedCallback(_ =>
                {
                    awsReady = false;
                    ResetTerraform();
                });
            terraform.RegisterValueChangedCallback(_ => ResetTerraform());
            cidr.RegisterValueChangedCallback(_ => InvalidateClusterPlans());
            runtime.RegisterValueChangedCallback(_ => InvalidatePackage());
            serverProfile.RegisterValueChangedCallback(_ => { SaveProgress("ServerBuilt", false); InvalidatePackage(); });
            webProfile.RegisterValueChangedCallback(_ => { SaveProgress("WebBuilt", false); InvalidatePackage(); });
            Refresh();
        }

        private void OnEnable() => EditorApplication.update += UpdateOperation;

        private void OnDisable()
        {
            EditorApplication.update -= UpdateOperation;
            DestroyQr();
        }

        private Foldout Step(string title)
        {
            var section = new Foldout { text = title, value = true, viewDataKey = title };
            section.AddToClassList("deployment-step");
            inputs.Add(section);
            return section;
        }

        private static VisualElement Row(VisualElement parent)
        {
            var row = new VisualElement();
            row.AddToClassList("deployment-row");
            parent.Add(row);
            return row;
        }

        private static Button ActionButton(VisualElement parent, string title, Action action)
        {
            var button = new Button(action) { text = title };
            button.AddToClassList("deployment-action");
            parent.Add(button);
            return button;
        }

        private static void Help(VisualElement parent, string message)
        {
            var icon = new Label("ⓘ") { tooltip = message };
            icon.AddToClassList("help-icon");
            parent.Add(icon);
        }

        private (string plan, string apply, bool ready, string confirmation) ClusterPlan() => clusterMode.index switch
        {
            1 => ("PlanEdge", "ApplyEdge", canPublish,
                "Apply the reviewed CloudFront plan and publish the HTTPS browser endpoint? AWS resources can incur charges."),
            2 => ("PlanStop", "Stop", canStop,
                "Apply the reviewed shutdown plan? The image registry, claims volume, and CloudFront hostname are retained."),
            _ => ("Plan", "Start", canStart,
                "Apply the reviewed infrastructure plan? AWS resources can incur charges.")
        };

        private void ReviewClusterPlan()
        {
            var plan = ClusterPlan();
            if (!plan.ready)
            {
                Run(plan.plan);
                return;
            }

            if (EditorUtility.DisplayDialog("Apply reviewed plan", plan.confirmation, "Apply", "Cancel"))
                Run(plan.apply);
        }

        private static Label StepStatus(VisualElement parent)
        {
            var label = new Label();
            label.AddToClassList("step-status");
            parent.Add(label);
            return label;
        }

        private static bool Progress(string key) => SessionState.GetBool(Preferences + key, false);
        private static void SaveProgress(string key, bool value) => SessionState.SetBool(Preferences + key, value);

        private void ResetTerraform()
        {
            terraformReady = clusterReady = false;
            joinUrl = nativeAddress = null;
            InvalidateClusterPlans();
        }

        private void InvalidateClusterPlans()
        {
            canStart = canStop = canPublish = false;
            Refresh();
        }

        private void InvalidatePackage()
        {
            SaveProgress("Packaged", false);
            Refresh();
        }

        private static TextField Text(VisualElement parent, string label, string key, string fallback)
        {
            var field = new TextField(label) { value = EditorPrefs.GetString(Preferences + key, fallback) };
            field.RegisterValueChangedCallback(e => EditorPrefs.SetString(Preferences + key, e.newValue));
            parent.Add(field);
            return field;
        }

        private static TextField Folder(VisualElement parent, string label, string key, string fallback)
        {
            var row = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            parent.Add(row);
            var field = Text(row, label, key, fallback);
            field.style.flexGrow = 1;
            row.Add(new Button(() =>
            {
                var selection = EditorUtility.OpenFolderPanel(label, field.value, "");
                if (selection.Length > 0) field.value = selection;
            }) { text = "Browse" });
            return field;
        }

        private static ObjectField Profile(VisualElement parent, string label, string key, string fallback)
        {
            string defaultPath = "Assets/Settings/Build Profiles/" + fallback + ".asset";
            var field = new ObjectField(label)
            {
                objectType = typeof(BuildProfile),
                allowSceneObjects = false,
                value = AssetDatabase.LoadAssetAtPath<BuildProfile>(EditorPrefs.GetString(Preferences + key, defaultPath))
            };
            field.RegisterValueChangedCallback(e => EditorPrefs.SetString(Preferences + key, AssetDatabase.GetAssetPath(e.newValue)));
            parent.Add(field);
            return field;
        }

        private static bool HasLinuxServerSupport()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneLinux64))
                return false;
            string engine = BuildPipeline.GetPlaybackEngineDirectory(BuildTarget.StandaloneLinux64, BuildOptions.None);
            if (string.IsNullOrEmpty(engine)) return false;
            string variations = Path.Combine(engine, "Variations");
            if (!Directory.Exists(variations)) return false;
            foreach (string player in Directory.EnumerateDirectories(variations, "linux64_server_*"))
            {
                if (File.Exists(Path.Combine(player, "LinuxPlayer"))) return true;
            }
            return false;
        }

        private void InstallLinuxSupport()
        {
            if (HasLinuxServerSupport())
            {
                Append("Linux Dedicated Server Build Support is already installed.");
            }
            else
            {
                Append("In Unity Hub, open Installs, select Add modules for this Editor, then install Linux Dedicated Server Build Support and restart Unity.");
                Application.OpenURL("https://docs.unity.com/en-us/engine/6000.6/manual/platform-specific/dedicated-server/get-started/requirements");
            }
            Refresh();
        }

        private void Build(ObjectField field, bool server)
        {
            try
            {
                if (server && !HasLinuxServerSupport())
                    throw new InvalidOperationException("Install Linux Dedicated Server Build Support before building the server.");
                if (field.value is not BuildProfile buildProfile) throw new InvalidOperationException("Select a build profile.");
                // BuildProfile stores the platform and standalone subtarget in serialized fields.
                using var settings = new SerializedObject(buildProfile);
                int? target = settings.FindProperty("m_BuildTarget")?.intValue;
                int? subtarget = settings.FindProperty("m_Subtarget")?.intValue;
                if (server && (target != (int)BuildTarget.StandaloneLinux64 || subtarget != (int)StandaloneBuildSubtarget.Server))
                    throw new InvalidOperationException("Select a Linux x64 Dedicated Server build profile.");
                if (!server && target != (int)BuildTarget.WebGL)
                    throw new InvalidOperationException("Select a Web build profile.");
                if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                string destination = Path.Combine(Output, server ? "linux" : "web");
                Directory.CreateDirectory(destination);
                string executable = server ? Path.Combine(destination, "NativeSoccer.x86_64") : destination;
                SaveProgress(server ? "ServerBuilt" : "WebBuilt", false);
                InvalidatePackage();
                Append(server ? "> Unity BuildPipeline (Linux Dedicated Server)" : "> Unity BuildPipeline (Web)");
                var report = BuildPipeline.BuildPlayer(new BuildPlayerWithProfileOptions
                {
                    buildProfile = buildProfile,
                    locationPathName = executable
                });
                bool succeeded = report.summary.result == BuildResult.Succeeded;
                SaveProgress(server ? "ServerBuilt" : "WebBuilt", succeeded);
                result = succeeded ? "Build complete" : "Build failed";
                failed = !succeeded;
                Append(succeeded
                    ? $"Build ready at {destination}"
                    : $"Build result: {report.summary.result}. See the Unity Console.");
            }
            catch (Exception error) { result = "Failed"; failed = true; Append(error.Message); }
            Refresh();
        }

        private void Run(string action)
        {
            if (operation != null) return;
            try
            {
                string script = Path.GetFullPath(Path.Combine(integration.value, "atlasnet-development.ps1"));
                if (!File.Exists(script))
                    throw new FileNotFoundException("Select the AtlasNet integrations/UnityNative/terraform folder.");
                string command = "& " + Argument(script) + " -Action " + Argument(action);
                if (action != "CheckAws" && action != "CheckDocker")
                {
                    if (string.IsNullOrWhiteSpace(terraform.value))
                        throw new InvalidOperationException("Select the Terraform configuration folder.");
                    command += " -TerraformDirectory " + Argument(Path.GetFullPath(terraform.value));
                }
                if (action != "CheckTerraform" && action != "CheckDocker")
                    command += " -AwsProfile " + Argument(profile.value);
                if (action == "Package")
                    command += " -RuntimeDirectory " + Argument(runtime.value) +
                        " -ServerDirectory " + Argument(Path.Combine(Output, "linux"));
                if (action == "Package" && WebBuildReady())
                    command += " -WebDirectory " + Argument(Path.Combine(Output, "web"));
                if (action == "Plan" || action == "Start" || action == "PlanStop" || action == "Stop")
                    command += " -ApiCidr " + Argument(cidr.value);
                if (action != "CheckAws" && action != "CheckTerraform" && action != "CheckDocker" && action != "Package")
                    command += " -Workers " + workers.value;
                command += " -OutputDirectory " + Argument(Path.Combine(Output, "deployment"));
                string executionPolicy = Application.platform == RuntimePlatform.WindowsEditor ? " -ExecutionPolicy RemoteSigned" : "";
                var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = FindPowerShell(),
                        Arguments = "-NoProfile -NonInteractive" + executionPolicy + " -EncodedCommand " +
                            Convert.ToBase64String(Encoding.Unicode.GetBytes(command)),
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    }
                };
                process.OutputDataReceived += (_, e) => { if (e.Data != null) Lines.Enqueue(e.Data); };
                process.ErrorDataReceived += (_, e) => { if (e.Data != null) Lines.Enqueue(e.Data); };
                try
                {
                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                }
                catch (Win32Exception error)
                {
                    process.Dispose();
                    throw new InvalidOperationException(
                        $"Could not launch PowerShell (error {error.NativeErrorCode}). Check that the system PowerShell executable is available.");
                }
                catch { process.Dispose(); throw; }
                operation = process;
                running = action;
                if (action == "Deploy" || action == "Status" || action == "Stop" || action == "Start") joinUrl = nativeAddress = null;
                if (action == "CheckAws") { awsReady = false; ResetTerraform(); }
                if (action == "CheckTerraform") ResetTerraform();
                if (action == "ClusterStatus" || action == "Start" || action == "Stop") clusterReady = false;
                if (action == "Plan" || action == "Start") canStart = false;
                if (action == "PlanStop" || action == "Stop") canStop = false;
                if (action == "PlanEdge" || action == "ApplyEdge" || action == "Start" || action == "Stop") canPublish = false;
                if (action == "CheckDocker" || action == "Package") dockerReady = false;
                if (action == "Package") SaveProgress("Packaged", false);
                Append("> " + action);
            }
            catch (Exception error) { result = "Failed"; failed = true; Append(error.Message); }
            Refresh();
        }

        private static string FindPowerShell()
        {
            if (Application.platform == RuntimePlatform.WindowsEditor)
            {
                string windowsPowerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
                if (File.Exists(windowsPowerShell)) return windowsPowerShell;
                throw new FileNotFoundException("Built-in Windows PowerShell was not found. Check that the system PowerShell executable is available.");
            }

            string paths = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string entry in paths.Split(Path.PathSeparator))
            {
                string directory = entry.Trim().Trim('"');
                if (!Path.IsPathRooted(directory)) continue;
                string candidate = Path.Combine(directory, "pwsh");
                if (File.Exists(candidate)) return candidate;
            }
            throw new FileNotFoundException("PowerShell was not found on PATH. Install PowerShell or add it to PATH.");
        }

        private static string Argument(string value)
        {
            string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
            return $"([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{encoded}')))";
        }

        private void UpdateOperation()
        {
            if (operation == null) return;
            bool finished = operation.HasExited;
            if (finished) operation.WaitForExit();
            bool changed = false;
            while (Lines.TryDequeue(out string line))
            {
                if (line.StartsWith("Browser: https://", StringComparison.Ordinal)) joinUrl = line.Substring(9);
                if (line.StartsWith("Native UDP: ", StringComparison.Ordinal)) nativeAddress = line.Substring(12);
                Append(line);
                changed = true;
            }
            if (finished)
            {
                int exitCode = operation.ExitCode;
                failed = exitCode != 0;
                result = failed ? $"{running} failed. See activity below." : $"{running} complete";
                Append($"{running} finished with exit code {exitCode}.");
                if (exitCode == 0)
                {
                    switch (running)
                    {
                        case "CheckAws": awsReady = true; break;
                        case "CheckTerraform": terraformReady = true; break;
                        case "ClusterStatus":
                        case "Start": clusterReady = true; break;
                        case "Plan": canStart = true; break;
                        case "PlanStop": canStop = true; break;
                        case "PlanEdge": canPublish = true; break;
                        case "CheckDocker": dockerReady = true; break;
                        case "Package": dockerReady = true; SaveProgress("Packaged", true); break;
                    }
                }
                else if (running == "Deploy" || running == "Status") joinUrl = nativeAddress = null;
                operation.Dispose();
                operation = null;
                running = null;
                changed = true;
            }
            if (changed) Refresh();
        }

        private static void Append(string line)
        {
            Transcript.AppendLine(line);
            if (Transcript.Length > 65_536) Transcript.Remove(0, Transcript.Length - 65_536);
        }

        private static bool WebBuildReady() => Progress("WebBuilt") && File.Exists(Path.Combine(Output, "web", "index.html"));

        private void Refresh()
        {
            if (log == null) return;
            bool idle = operation == null;
            bool serverReady = Progress("ServerBuilt") && File.Exists(Path.Combine(Output, "linux", "NativeSoccer.x86_64"));
            bool webReady = WebBuildReady();
            bool packaged = Progress("Packaged") && File.Exists(Path.Combine(Output, "deployment", "release.json"));
            inputs.SetEnabled(idle);
            SetStepAvailable(terraformStep, awsReady);
            clusterManagement.SetEnabled(terraformReady);
            SetStepAvailable(buildStep, awsReady && terraformReady);
            SetStepAvailable(packageStep, awsReady && terraformReady && serverReady);
            SetStepAvailable(clusterStep, awsReady && terraformReady && packaged);
            SetStepAvailable(deployStep, awsReady && terraformReady && clusterReady && packaged);
            applyClusterPlan.text = ClusterPlan().ready ? "Apply reviewed plan" : "Apply plan";
            awsStatus.text = awsReady ? "AWS verified" : "";
            terraformStatus.text = terraformReady ? "Configuration valid" : "";
            bool linuxInstalled = HasLinuxServerSupport();
            buildLinux.SetEnabled(linuxInstalled);
            linuxStatus.text = linuxInstalled ? "Installed" : "Required";
            linuxStatus.EnableInClassList("command-error", !linuxInstalled);
            containerize.SetEnabled(dockerReady);
            dockerStatus.text = dockerReady ? "Linux engine ready" : "Validate Docker";
            buildStatus.text = serverReady && webReady ? "Server and Web ready" : serverReady ? "Server ready" : webReady ? "Web ready" : "";
            packageStatus.text = packaged ? (webReady ? "Server and Web packaged" : "Server packaged") : "";
            clusterStatus.text = clusterReady ? "Cluster ready" : "";
            commandStatus.text = idle ? result ?? "Ready" : "Running " + running;
            commandStatus.EnableInClassList("command-error", idle && failed);
            nativeConnection.SetValueWithoutNotify(nativeAddress ?? "");
            copyNative.SetEnabled(nativeAddress != null);
            connection.SetValueWithoutNotify(joinUrl ?? "");
            openJoin.SetEnabled(joinUrl != null);
            copyJoin.SetEnabled(joinUrl != null);
            UpdateQr();
            string output = Transcript.ToString();
            if (log.text != output)
            {
                log.text = output;
                console.schedule.Execute(() => console.scrollOffset = new Vector2(0, console.verticalScroller.highValue));
            }
        }

        private static void SetStepAvailable(Foldout step, bool available)
        {
            step.SetEnabled(available);
            step.EnableInClassList("locked-step", !available);
        }

        private void UpdateQr()
        {
            if (!string.Equals(renderedUrl, joinUrl, StringComparison.Ordinal))
            {
                DestroyQr();
                renderedUrl = joinUrl;
                if (Uri.TryCreate(joinUrl, UriKind.Absolute, out var url) &&
                    (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps))
                {
                    const int border = 4;
                    var code = QrCode.EncodeText(joinUrl, QrCode.Ecc.Medium);
                    int size = code.Size + 2 * border;
                    var pixels = new Color32[size * size];
                    for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                        pixels[(size - y - 1) * size + x] = code.GetModule(x - border, y - border) ? Color.black : Color.white;
                    qrTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                    qrTexture.SetPixels32(pixels);
                    qrTexture.Apply(false, false);
                    // Use a whole number of display pixels per QR module.
                    int displaySize = size * Math.Max(1, 176 / size);
                    qrImage.style.width = displaySize;
                    qrImage.style.height = displaySize;
                    qrImage.image = qrTexture;
                }
            }
            qrImage.style.display = qrTexture == null ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private void DestroyQr()
        {
            if (qrImage != null) qrImage.image = null;
            if (qrTexture != null) DestroyImmediate(qrTexture);
            qrTexture = null;
            renderedUrl = null;
        }
    }
}
