using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using AtlasNet.Samples.Soccer.QrCodeGenerator;
using UnityEditor;
using UnityEditor.Build.Profile;
using UnityEditor.Build.Reporting;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.Networking;

namespace AtlasNet.Editor
{
    public sealed partial class AtlasNetDeploymentWindow : EditorWindow
    {
        private static readonly string Project = Path.GetDirectoryName(Application.dataPath);
        private const string DefaultBuildFolder = "AtlasNet Development";
        private static string BundledDeployment => Path.Combine(
            UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.atlasnet.unity").resolvedPath,
            "Deployment~");
        private static string LocalTerraform => Path.Combine(Project, ".atlasnet-deployment", "terraform");
        private static readonly string Preferences = "AtlasNet.Eks." + Project + ".";
        private static string BuildFolderName => EditorPrefs.GetString(Preferences + "BuildFolderName", DefaultBuildFolder);
        private static string BuildRelativePath => Path.Combine("Builds", BuildFolderName);
        private static string Output => Path.Combine(Project, BuildRelativePath);
        private static string WindowsRelativePath => EditorPrefs.GetString(Preferences + "WindowsOutput",
            Path.Combine("Builds", "AtlasNet-Windows"));
        private static string DisplayPath(string relative) => Path.DirectorySeparatorChar + relative;
        private static readonly ConcurrentQueue<string> Lines = new();
        private static Process operation;
        private static string running;
        private static string joinUrl, nativeAddress;
        private static string result;
        private static bool failed;
        private static string clusterPlanSummary;
        private static readonly StringBuilder Transcript = new();

        private TextField integration, terraform, profile, cidr, runtime;
        private IntegerField workers;
        private ObjectField serverProfile, webProfile, windowsProfile;
        private VisualElement inputs;
        private Foldout terraformStep, buildStep, nativeStep, packageStep, startStep, deployStep, teardownStep;
        private Button deployBuild, buildLinux, containerize;
        private Label awsStatus, terraformStatus, linuxStatus, buildStatus, dockerStatus, runtimeStatus, packageStatus, deployStatus;
        private Image qrImage;
        private Texture2D qrTexture;
        private string renderedUrl;
        private ScrollView console;
        private Label log, commandStatus;
        private UnityWebRequest cidrLookup;
        private static bool awsReady, terraformReady, dockerReady, runtimeReady, canStart, canStop, canPublish;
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
            var logo = new Image
            {
                image = AssetDatabase.LoadAssetAtPath<Texture2D>(
                    "Packages/com.atlasnet.unity/Editor/Inspectors/AtlasNetLogo.png"),
                scaleMode = ScaleMode.ScaleToFit,
                tooltip = "AtlasNet"
            };
            logo.AddToClassList("banner-logo");
            banner.Add(logo);
            var title = new Label("AtlasNet");
            title.AddToClassList("banner-title");
            banner.Add(title);
            scroll.Add(banner);

            inputs = new VisualElement();
            scroll.Add(inputs);
            AddTargetTabs();
            var setup = Step("1. Connect to AWS");
            cloudSetup = setup;
            localSetup = Step("1. Check local requirements");
            AddLocalRequirements();
            var sibling = Path.GetFullPath(Path.Combine(Project, "..", "AtlasNet", "integrations", "UnityNative", "terraform"));
            integration = Folder(setup, "Integration tools", "Integration", Path.Combine(BundledDeployment, "terraform"));
            profile = Text(setup, "AWS CLI profile", "Profile", "default");
            var setupActions = Row(setup);
            if (Application.platform == RuntimePlatform.WindowsEditor)
                ActionButton(setupActions, "Sign in to AWS", SignInToAws);
            else
                ActionButton(setupActions, "Copy AWS sign-in command", () => EditorGUIUtility.systemCopyBuffer = AwsSignInCommand());
            ActionButton(setupActions, "Validate AWS", () => Run("CheckAws")).AddToClassList("primary");
            awsStatus = StepStatus(setupActions);

            buildStep = Step("2. Build your game");
            var buildFolder = new TextField("Build Folder Name") { value = BuildFolderName, isDelayed = true };
            buildFolder.tooltip = "A folder inside this project's Builds directory.";
            buildStep.Add(buildFolder);
            var buildPathRow = Row(buildStep);
            var buildPath = new TextField("Build output path") { isReadOnly = true, value = DisplayPath(BuildRelativePath) };
            buildPath.style.flexGrow = 1;
            buildPathRow.Add(buildPath);
            ActionButton(buildPathRow, "Reveal folder", () => RevealBuildFolder(Output));
            buildFolder.RegisterValueChangedCallback(e =>
            {
                string name = e.newValue.Trim();
                if (!IsBuildFolderName(name))
                {
                    buildFolder.SetValueWithoutNotify(BuildFolderName);
                    result = "Enter a single build folder name without a path.";
                    failed = true;
                    Refresh();
                    return;
                }

                buildFolder.SetValueWithoutNotify(name);
                if (name == BuildFolderName) return;
                EditorPrefs.SetString(Preferences + "BuildFolderName", name);
                buildPath.SetValueWithoutNotify(DisplayPath(BuildRelativePath));
                result = null;
                failed = false;
                InvalidateClusterPlans();
            });

            var linuxRequirements = Row(buildStep);
            linuxRequirements.Add(new Label("Linux Dedicated Server Build Support"));
            Help(linuxRequirements, "Required to build the headless Linux x64 server for AtlasNet. In Unity Hub, open Installs, choose Add modules for this Editor version, and select Linux Dedicated Server Build Support. Restart the Editor after installation.");
            ActionButton(linuxRequirements, "Install", InstallLinuxSupport).AddToClassList("requirement-action");
            linuxStatus = StepStatus(linuxRequirements);
            ActionButton(buildStep, "Open Build Profiles", OpenProfiles);
            serverProfile = Profile(buildStep, "Linux Dedicated Server", "ServerProfile", BuildKind.LinuxServer);
            webProfile = Profile(buildStep, "Web client", "WebProfile", BuildKind.Web);
            var buildActions = Row(buildStep);
            buildLinux = ActionButton(buildActions, "Build server", () => Build(serverProfile, BuildKind.LinuxServer));
            ActionButton(buildActions, "Build Web client", () => Build(webProfile, BuildKind.Web));
            Help(buildActions, "Build the Web client for browser players. Unity switches profiles and resumes the build automatically.");
            buildStatus = StepStatus(buildActions);

            nativeStep = Step("2.5. Build native clients (optional)");
            windowsProfile = Profile(nativeStep, "Windows client", "WindowsProfile", BuildKind.WindowsClient);
            var nativePathRow = Row(nativeStep);
            var nativePath = new TextField("Build output path") { value = DisplayPath(WindowsRelativePath), isDelayed = true };
            nativePath.style.flexGrow = 1;
            nativePathRow.Add(nativePath);
            nativePath.RegisterValueChangedCallback(change =>
            {
                var parts = change.newValue.Trim().Replace('\\', '/').TrimStart('/').Split('/');
                if (parts.Length < 2 || !string.Equals(parts[0], "Builds", StringComparison.OrdinalIgnoreCase) ||
                    Array.Exists(parts, part => part != part.Trim() || !IsBuildFolderName(part)))
                {
                    nativePath.SetValueWithoutNotify(DisplayPath(WindowsRelativePath));
                    result = "Enter a project-relative Windows build folder under Builds.";
                    failed = true;
                    Refresh();
                    return;
                }

                parts[0] = "Builds";
                EditorPrefs.SetString(Preferences + "WindowsOutput", Path.Combine(parts));
                nativePath.SetValueWithoutNotify(DisplayPath(WindowsRelativePath));
                result = null;
                failed = false;
                Refresh();
            });
            ActionButton(nativePathRow, "Reveal folder",
                () => RevealBuildFolder(Path.Combine(Project, WindowsRelativePath)));
            var nativeActions = Row(nativeStep);
            ActionButton(nativeActions, "Build Windows client", () => Build(windowsProfile, BuildKind.WindowsClient));
            Help(nativeActions, "Builds AtlasNetClient.exe in the selected Windows output folder for native UDP clients.");

            packageStep = Step("3. Containerize your server");
            var dockerRequirements = Row(packageStep);
            dockerRequirements.Add(new Label("Docker installed and running"));
            Help(dockerRequirements, "Start Docker and use a Linux container engine. Validate checks that Unity can find the Docker CLI and reach its running engine.");
            ActionButton(dockerRequirements, "Validate", () => Run("CheckDocker")).AddToClassList("requirement-action");
            dockerStatus = StepStatus(dockerRequirements);
            string buildRoot = Path.GetFullPath(Path.Combine(sibling, "..", "..", "..", "build"));
            string unityRuntime = Path.Combine(buildRoot, "unity-linux-runtime");
            runtime = Folder(packageStep, "Linux AtlasNet binaries", "Runtime",
                Directory.Exists(unityRuntime) ? unityRuntime : buildRoot);
            var runtimeActions = Row(packageStep);
            ActionButton(runtimeActions, "Validate AtlasNet Runtime", () => Run("CheckRuntime"));
            Help(runtimeActions, "Checks the selected folder for the Unity Linux x64 binaries and required ingress support before Docker packages the server.");
            runtimeStatus = StepStatus(runtimeActions);
            var packageActions = Row(packageStep);
            containerize = ActionButton(packageActions, "Containerize with Docker", () => Run("Package"));
            packageStatus = StepStatus(packageActions);

            terraformStep = Step("4. Validate Terraform");
            terraform = Folder(terraformStep, "Terraform configuration", "Terraform", LocalTerraform);
            var terraformActions = Row(terraformStep);
            ActionButton(terraformActions, "Validate Terraform", () => Run("CheckTerraform"));
            terraformStatus = StepStatus(terraformActions);

            startStep = Step("5. Start/Update EKS Cluster");
            var cidrRow = Row(startStep);
            cidr = Text(cidrRow, "Allowed admin IP (CIDR)", "Cidr", "");
            cidr.style.flexGrow = 1;
            cidr.tooltip = "Your public IPv4 address followed by /32, such as 203.0.113.10/32.";
            var detectIp = ActionButton(cidrRow, "Use my public IP", DetectAdminCidr);
            detectIp.tooltip = "Look up your current public IPv4 using AWS and fill in the /32 CIDR.";
            workers = new IntegerField("Worker count") { value = EditorPrefs.GetInt(Preferences + "Workers", 4) };
            workers.RegisterValueChangedCallback(e =>
            {
                EditorPrefs.SetInt(Preferences + "Workers", e.newValue);
                InvalidateClusterPlans();
            });
            startStep.Add(workers);
            var startActions = Row(startStep);
            ActionButton(startActions, "Start/update cluster", () => Run("Plan")).AddToClassList("primary");
            Help(startActions, "Generates a Terraform plan and opens a confirmation to apply it. Skip this if the cluster already has the desired settings.\n\nterraform init\nterraform validate\nterraform plan -out=start.tfplan\nterraform show -json start.tfplan\nterraform apply start.tfplan");

            deployStep = Step("6. Upload and Deploy to EKS");
            var browser = new Foldout { text = "Browser endpoint (Web builds)", value = true };
            deployStep.Add(browser);
            var browserActions = Row(browser);
            ActionButton(browserActions, "Publish browser endpoint", () => Run("PlanEdge"));
            Help(browserActions, "Publish the HTTPS endpoint after EKS starts if browsers will join. The tool opens an apply confirmation after generating the CloudFront plan.");
            var deployActions = Row(deployStep);
            deployBuild = ActionButton(deployActions, "Upload and deploy build", () => Run("Deploy"));
            deployBuild.AddToClassList("primary");
            ActionButton(deployActions, "Refresh status", () => Run("Status"));
            Help(deployActions, "Checks EKS readiness, uploads the packaged images to Amazon ECR, and deploys them to Kubernetes.");
            deployStatus = StepStatus(deployStep);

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

            teardownStep = Step("7. Teardown EKS");
            var stopActions = Row(teardownStep);
            ActionButton(stopActions, "Teardown EKS", () => Run("PlanStop")).AddToClassList("destructive");
            Help(stopActions, "Generates a shutdown plan and opens an apply confirmation. Uses the settings from Start/Update EKS Cluster. The image registry, claims volume, and CloudFront hostname are retained.\n\nterraform init\nterraform validate\nterraform output -raw cluster_name\nterraform state list\nterraform plan -destroy -target=... -out=stop.tfplan\nterraform show -json stop.tfplan\nterraform apply stop.tfplan");

            localCluster = Step("3. Run local cluster");
            AddLocalCluster();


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

            foreach (var field in new[] { integration, profile })
                field.RegisterValueChangedCallback(_ =>
                {
                    awsReady = false;
                    ResetTerraform();
                });
            terraform.RegisterValueChangedCallback(_ => ResetTerraform());
            cidr.RegisterValueChangedCallback(_ => InvalidateClusterPlans());
            runtime.RegisterValueChangedCallback(_ =>
            {
                runtimeReady = false;
                InvalidatePackage();
            });
            serverProfile.RegisterValueChangedCallback(_ => { SetArtifactStale("Server", true); InvalidatePackage(); });
            webProfile.RegisterValueChangedCallback(_ => { SetArtifactStale("Web", true); InvalidatePackage(); });
            SelectTarget(EditorPrefs.GetBool(Preferences + "LocalTab", true));
        }

        private void OnEnable() => EditorApplication.update += UpdateOperation;

        private void OnDisable()
        {
            StopWatching();
            EditorApplication.update -= UpdateOperation;
            EditorApplication.delayCall -= ConfirmStartPlan;
            EditorApplication.delayCall -= ConfirmStopPlan;
            EditorApplication.delayCall -= ConfirmBrowserPlan;
            var request = cidrLookup;
            cidrLookup = null;
            request?.Dispose();
            DestroyQr();
        }

        private void DetectAdminCidr()
        {
            if (operation != null || cidrLookup != null) return;

            var request = UnityWebRequest.Get("https://checkip.amazonaws.com");
            request.timeout = 10;
            cidrLookup = request;
            try
            {
                request.SendWebRequest().completed += _ => CompleteAdminCidrLookup(request);
            }
            catch (Exception error)
            {
                cidrLookup = null;
                request.Dispose();
                ReportAdminCidrFailure(error.Message);
            }
            Refresh();
        }

        private void CompleteAdminCidrLookup(UnityWebRequest request)
        {
            if (cidrLookup != request) return;
            cidrLookup = null;
            using (request)
            {
                if (request.result == UnityWebRequest.Result.Success &&
                    TryGetAdminCidr(request.downloadHandler.text, out string detected))
                {
                    result = "Admin CIDR filled in.";
                    failed = false;
                    cidr.value = detected;
                }
                else
                {
                    ReportAdminCidrFailure(request.error ?? "AWS did not return an IPv4 address.");
                }
            }
            Refresh();
        }

        private static bool TryGetAdminCidr(string response, out string detected)
        {
            string candidate = response.Trim();
            if (IPAddress.TryParse(candidate, out var address) && address.AddressFamily == AddressFamily.InterNetwork &&
                candidate == address.ToString())
            {
                detected = candidate + "/32";
                return true;
            }
            detected = null;
            return false;
        }

        private static void ReportAdminCidrFailure(string error)
        {
            result = "Could not detect your public IPv4. Enter the CIDR manually.";
            failed = true;
            Append(error);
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

        private void ConfirmStartPlan() =>
            ConfirmPlan(canStart, "Start", "Start/update EKS cluster", "Apply this plan? AWS resources can incur charges.", "Apply");

        private void ConfirmStopPlan() =>
            ConfirmPlan(canStop, "Stop", "Teardown EKS",
                "Remove the EKS cluster and workers? The image registry, claims volume, and CloudFront hostname are retained.", "Tear down");

        private void ConfirmBrowserPlan() =>
            ConfirmPlan(canPublish, "ApplyEdge", "Publish browser endpoint",
                "Apply this plan to publish or update the CloudFront HTTPS endpoint? AWS resources can incur charges.", "Publish");

        private void ConfirmPlan(bool ready, string action, string title, string message, string confirm)
        {
            if (operation != null || !ready) return;
            canStart = canStop = canPublish = false;
            string summary = clusterPlanSummary ?? "The Terraform plan is ready. See Output for details.";
            if (EditorUtility.DisplayDialog(title, summary + "\n\n" + message, confirm, "Cancel"))
                Run(action);
            else
            {
                result = title + " canceled.";
                Refresh();
            }
        }

        private static Label StepStatus(VisualElement parent)
        {
            var label = new Label();
            label.AddToClassList("step-status");
            parent.Add(label);
            return label;
        }

        private static bool IsBuildFolderName(string name) =>
            name.Length > 0 && !name.EndsWith(".", StringComparison.Ordinal) &&
            name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
            !name.Contains("/") && !name.Contains("\\") && !name.Contains(":") &&
            (Application.platform != RuntimePlatform.WindowsEditor ||
             !System.Text.RegularExpressions.Regex.IsMatch(name,
                 @"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|$)",
                 System.Text.RegularExpressions.RegexOptions.IgnoreCase));

        private void RevealBuildFolder(string directory)
        {
            try
            {
                Directory.CreateDirectory(directory);
                EditorUtility.RevealInFinder(directory);
            }
            catch (Exception error)
            {
                result = "Could not reveal the build folder. See Output.";
                failed = true;
                Append(error.Message);
                Refresh();
            }
        }

        private static string ProgressKey(string key) => BuildFolderName == DefaultBuildFolder
            ? Preferences + key
            : Preferences + "BuildFolder." + BuildFolderName + "." + key;

        private static bool ArtifactReady(string artifact, string path) =>
            !EditorPrefs.GetBool(ProgressKey(artifact + "NeedsRefresh"), false) && File.Exists(Path.Combine(Output, path));

        private static void SetArtifactStale(string artifact, bool stale) =>
            EditorPrefs.SetBool(ProgressKey(artifact + "NeedsRefresh"), stale);

        private void ResetTerraform()
        {
            terraformReady = false;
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
            SetArtifactStale("Package", true);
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

        private static void OpenProfiles()
        {
            if (!EditorApplication.ExecuteMenuItem("File/Build Profiles"))
                EditorUtility.DisplayDialog("Build Profiles", "Open File > Build Profiles in Unity.", "OK");
        }

        private static BuildTarget Target(BuildKind kind) => kind switch
        {
            BuildKind.LinuxServer => BuildTarget.StandaloneLinux64,
            BuildKind.WindowsClient => BuildTarget.StandaloneWindows64,
            _ => BuildTarget.WebGL
        };

        private static bool Matches(BuildProfile profile, BuildKind kind)
        {
            if (!profile) return false;
            using var settings = new SerializedObject(profile);
            return settings.FindProperty("m_BuildTarget")?.intValue == (int)Target(kind) &&
                (kind == BuildKind.Web || settings.FindProperty("m_Subtarget")?.intValue ==
                    (int)(kind == BuildKind.LinuxServer ? StandaloneBuildSubtarget.Server : StandaloneBuildSubtarget.Player));
        }

        private static BuildProfile DetectProfile(BuildKind kind, string key)
        {
            var saved = EditorPrefs.GetString(Preferences + key, "");
            var path = string.IsNullOrEmpty(saved) ? "" : saved.EndsWith(".asset") ? saved : AssetDatabase.GUIDToAssetPath(saved);
            if (!string.IsNullOrEmpty(path) && AssetDatabase.LoadAssetAtPath<BuildProfile>(path) is BuildProfile selected && Matches(selected, kind))
                return selected;
            var matches = AssetDatabase.FindAssets("t:BuildProfile", new[] { "Assets" })
                .Select(id => AssetDatabase.LoadAssetAtPath<BuildProfile>(AssetDatabase.GUIDToAssetPath(id)))
                .Where(candidate => Matches(candidate, kind)).ToArray();
            // Do not silently choose between release, debug and other variants.
            return matches.Length == 1 ? matches[0] : matches.FirstOrDefault(candidate => candidate == BuildProfile.GetActiveBuildProfile());
        }

        private ObjectField Profile(VisualElement parent, string label, string key, BuildKind kind)
        {
            var row = Row(parent);
            var field = new ObjectField(label) {
                objectType = typeof(BuildProfile), allowSceneObjects = false, value = DetectProfile(kind, key)
            };
            field.style.flexGrow = 1;
            row.Add(field);
            var edit = ActionButton(row, "Edit", () => AssetDatabase.OpenAsset(field.value));
#if UNITY_6000_7_OR_NEWER
            var create = ActionButton(row, "Create", () =>
            {
                // Unity platform identifiers are stable across projects.
                var id = kind switch
                {
                    BuildKind.LinuxServer => "91d938b35f6f4798811e41f2acf9377f",
                    BuildKind.WindowsClient => "4e3c793746204150860bf175a9a41a05",
                    _ => "84a3bb9e7420477f885e98145999eb20"
                };
                try
                {
                    BuildProfile.CreateBuildProfile(new UnityEngine.GUID(id), "AtlasNet - " + label, ProfileCreated);
                }
                catch (Exception e) { Append(e.Message); Refresh(); }
            });
            create.tooltip = "Create a profile using the project's global scene list. Install the target module first.";
#endif
            void UpdateButtons()
            {
                edit.SetEnabled(field.value != null);
#if UNITY_6000_7_OR_NEWER
                create.style.display = field.value ? DisplayStyle.None : DisplayStyle.Flex;
#endif
            }
            field.RegisterValueChangedCallback(e =>
            {
                if (e.newValue && !Matches((BuildProfile)e.newValue, kind))
                {
                    field.SetValueWithoutNotify(e.previousValue);
                    Append($"Select a compatible {label} profile.");
                    Refresh();
                    return;
                }
                EditorPrefs.SetString(Preferences + key, e.newValue ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(e.newValue)) : "");
                UpdateButtons();
            });
            UpdateButtons();
            return field;
        }

        private void ProfileCreated(BuildProfile created)
        {
            if (!created) { Append("Could not create profile. Check installed platform modules."); Refresh(); return; }
            var field = Matches(created, BuildKind.Web) ? webProfile :
                Matches(created, BuildKind.LinuxServer) ? serverProfile : windowsProfile;
            field.value = created;
            Selection.activeObject = created;
        }

        private static void SeedLocalTerraform()
        {
            string source = Path.Combine(BundledDeployment, "terraform");
            foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(LocalTerraform, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                if (!File.Exists(target)) File.Copy(file, target);
            }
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
                var version = Application.unityVersion.Split('.');
                Application.OpenURL($"https://docs.unity.com/en-us/engine/{version[0]}.{version[1]}/manual/platform-specific/dedicated-server/get-started/requirements");
            }
            Refresh();
        }

        private enum BuildKind { LinuxServer, Web, WindowsClient }

        [SerializeField] private BuildProfile pendingProfile;
        [SerializeField] private BuildKind pendingKind;

        private void ResumeBuild()
        {
            if (!pendingProfile || serverProfile == null || EditorApplication.isCompiling || EditorApplication.isUpdating || BuildPipeline.isBuildingPlayer) return;
            var field = pendingKind == BuildKind.Web ? webProfile : pendingKind == BuildKind.LinuxServer ? serverProfile : windowsProfile;
            var expected = pendingProfile;
            pendingProfile = null;
            if (EditorUtility.scriptCompilationFailed || field.value != expected)
            {
                Append("Build cancelled. Check compilation and selected profile.");
                Refresh();
                return;
            }
            Build(field, pendingKind, true);
        }

        private void Build(ObjectField field, BuildKind kind, bool resuming = false)
        {
            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Exit Play Mode before building.");
                if (kind == BuildKind.LinuxServer && !HasLinuxServerSupport())
                    throw new InvalidOperationException("Install Linux Dedicated Server Build Support before building the server.");
                if (field.value is not BuildProfile buildProfile) throw new InvalidOperationException("Select a build profile.");
                if (!Matches(buildProfile, kind)) throw new InvalidOperationException($"Select a compatible {kind} profile.");
#if UNITY_6000_7_OR_NEWER
                if (!buildProfile.GetScenesForBuild().Any())
                    throw new InvalidOperationException("Enable a startup scene in Build Profiles before building.");
#endif
                var (folder, filename, artifact) = kind switch
                {
                    BuildKind.LinuxServer => ("linux", "AtlasNetServer.x86_64", "Server"),
                    BuildKind.WindowsClient => ("windows", "AtlasNetClient.exe", (string)null),
                    _ => ("web", null, "Web")
                };
                if (BuildProfile.GetActiveBuildProfile() != buildProfile || EditorUserBuildSettings.activeBuildTarget != Target(kind))
                {
                    if (resuming) throw new InvalidOperationException("Unity did not activate the requested profile. Check installed platform modules.");
                    if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                    pendingKind = kind;
                    pendingProfile = buildProfile;
                    result = $"Switching to {buildProfile.name}";
                    Append(result);
                    BuildProfile.SetActiveBuildProfile(buildProfile);
                    Refresh();
                    return;
                }
                if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                string destination = kind == BuildKind.WindowsClient
                    ? Path.Combine(Project, WindowsRelativePath)
                    : Path.Combine(Output, folder);
                Directory.CreateDirectory(destination);
                string executable = filename == null ? destination : Path.Combine(destination, filename);
                if (artifact != null)
                {
                    SetArtifactStale(artifact, true);
                    InvalidatePackage();
                }
                Append($"> Unity BuildPipeline ({kind})");
                var report = BuildPipeline.BuildPlayer(new BuildPlayerWithProfileOptions
                {
                    buildProfile = buildProfile,
                    locationPathName = executable
                });
                bool succeeded = report.summary.result == BuildResult.Succeeded;
                if (artifact != null) SetArtifactStale(artifact, !succeeded);
                result = succeeded ? "Build complete" : "Build failed";
                failed = !succeeded;
                Append(succeeded
                    ? $"Build ready at {destination}"
                    : $"Build result: {report.summary.result}. See the Unity Console.");
            }
            catch (Exception error) { pendingProfile = null; result = "Failed"; failed = true; Append(error.Message); }
            Refresh();
        }

        private void Run(string action)
        {
            if (operation != null) return;
            try
            {
                string script = Path.GetFullPath(Path.Combine(integration.value, "atlasnet-development.ps1"));
                if (!File.Exists(script))
                    throw new FileNotFoundException("Select a folder containing atlasnet-development.ps1 or the bundled integration tools.");
                string command = "& " + Argument(script) + " -Action " + Argument(action);
                bool checksRuntime = action == "CheckRuntime" || action == "Package";
                if (action != "CheckAws" && action != "CheckDocker" && !checksRuntime)
                {
                    if (string.IsNullOrWhiteSpace(terraform.value))
                        throw new InvalidOperationException("Select the Terraform configuration folder.");
                    string configuration = Path.GetFullPath(terraform.value);
                    if (string.Equals(configuration, LocalTerraform, StringComparison.OrdinalIgnoreCase))
                        SeedLocalTerraform();
                    command += " -TerraformDirectory " + Argument(configuration);
                }
                if (action != "CheckTerraform" && action != "CheckDocker" && action != "CheckRuntime")
                    command += " -AwsProfile " + Argument(profile.value);
                if (checksRuntime)
                    command += " -RuntimeDirectory " + Argument(runtime.value);
                if (action == "Package")
                    command += " -ServerDirectory " + Argument(Path.Combine(Output, "linux"));
                if (checksRuntime && WebBuildReady())
                    command += " -WebDirectory " + Argument(Path.Combine(Output, "web"));
                if (action == "Plan" || action == "Start" || action == "PlanStop" || action == "Stop")
                    command += " -ApiCidr " + Argument(cidr.value);
                if (action != "CheckAws" && action != "CheckTerraform" && action != "CheckDocker" && !checksRuntime)
                    command += " -Workers " + workers.value;
                command += " -OutputDirectory " + Argument(Path.Combine(Output, "deployment"));
                command = "$ProgressPreference = 'SilentlyContinue'; $ErrorActionPreference = 'Stop'; " +
                    "try { " + command + "; exit 0 } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }";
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
                if (action == "Plan" || action == "PlanStop" || action == "PlanEdge")
                {
                    canStart = canStop = canPublish = false;
                    clusterPlanSummary = null;
                }
                if (action == "ApplyEdge" || action == "Start" || action == "Stop") canPublish = false;
                if (action == "CheckDocker") dockerReady = false;
                if (checksRuntime) runtimeReady = false;
                if (action == "Package") SetArtifactStale("Package", true);
                Append("> " + action);
            }
            catch (Exception error) { pendingProfile = null; result = "Failed"; failed = true; Append(error.Message); }
            Refresh();
        }

        private string AwsSignInCommand()
        {
            string escapedQuote = Application.platform == RuntimePlatform.WindowsEditor ? "''" : "'\\''";
            string profileArgument = string.IsNullOrWhiteSpace(profile.value)
                ? "" : " --profile '" + profile.value.Replace("'", escapedQuote) + "'";
            return "aws login" + profileArgument + " --region us-east-2 --remote";
        }

        private void SignInToAws()
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = FindPowerShell(),
                    Arguments = "-NoProfile -NoExit -EncodedCommand " +
                        Convert.ToBase64String(Encoding.Unicode.GetBytes(AwsBrowserSignInCommand(profile.value))),
                    UseShellExecute = true
                };
                using var signIn = Process.Start(startInfo);
                awsReady = false;
                ResetTerraform();
                result = "Finish AWS sign-in, then click Validate AWS.";
                failed = false;
                Append(result);
            }
            catch (Exception error)
            {
                result = "Could not open AWS sign-in. See Output.";
                failed = true;
                Append(error.Message);
                Append("In PowerShell, run: " + AwsSignInCommand());
            }
            Refresh();
        }

        private static string AwsBrowserSignInCommand(string profileName) =>
            "& aws login --region us-east-2" +
            (string.IsNullOrWhiteSpace(profileName) ? "" : " --profile " + Argument(profileName));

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
            ResumeBuild();
            PollLocalLogs();
            if (operation == null) return;
            bool finished = operation.HasExited;
            if (finished) operation.WaitForExit();
            bool changed = false;
            while (Lines.TryDequeue(out string line))
            {
                ReadLocalOutput(line);
                if (line.StartsWith("Browser: https://", StringComparison.Ordinal)) joinUrl = line.Substring(9);
                if (line.StartsWith("Native UDP: ", StringComparison.Ordinal)) nativeAddress = line.Substring(12);
                Append(line);
                if ((running == "Plan" || running == "PlanStop" || running == "PlanEdge") &&
                    (line.StartsWith("Plan: ", StringComparison.Ordinal) || line.StartsWith("No changes.", StringComparison.Ordinal)))
                    clusterPlanSummary = line;
                if (running == "CheckAws" &&
                    line.IndexOf("reauthenticate using 'aws login'", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (Application.platform == RuntimePlatform.WindowsEditor)
                        Append("Click Sign in to AWS to open the browser sign-in flow.");
                    Append("Manual sign-in command: " + AwsSignInCommand());
                    Append("Finish sign-in, then click Validate AWS again.");
                }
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
                        case "Plan":
                            canStart = true;
                            EditorApplication.delayCall += ConfirmStartPlan;
                            break;
                        case "PlanStop":
                            canStop = true;
                            EditorApplication.delayCall += ConfirmStopPlan;
                            break;
                        case "PlanEdge":
                            canPublish = true;
                            EditorApplication.delayCall += ConfirmBrowserPlan;
                            break;
                        case "CheckDocker": dockerReady = true; break;
                        case "CheckRuntime": runtimeReady = true; break;
                        case "Package": dockerReady = runtimeReady = true; SetArtifactStale("Package", false); break;
                    }
                }
                else if (running == "Deploy" || running == "Status") joinUrl = nativeAddress = null;
                FinishLocal(running, exitCode);
                operation.Dispose();
                operation = null;
                running = null;
                if (pendingLocal != null)
                {
                    string next = pendingLocal;
                    pendingLocal = null;
                    LocalCommand(next, "compose version --short");
                }
                changed = true;
            }
            if (changed) Refresh();
        }

        private static void Append(string line)
        {
            Transcript.AppendLine(line);
            if (Transcript.Length > 65_536) Transcript.Remove(0, Transcript.Length - 65_536);
        }

        private static bool WebBuildReady() => ArtifactReady("Web", Path.Combine("web", "index.html"));

        private void Refresh()
        {
            if (log == null) return;
            bool idle = !pendingProfile && operation == null && cidrLookup == null;
            bool serverReady = ArtifactReady("Server", Path.Combine("linux", "AtlasNetServer.x86_64"));
            bool webReady = WebBuildReady();
            bool packaged = ArtifactReady("Package", Path.Combine("deployment", "release.json"));
            inputs.SetEnabled(idle);
            SetStepAvailable(terraformStep, awsReady);
            bool localValidated = linuxEngine && composeAvailable;
            SetStepAvailable(buildStep, localSelected ? localValidated : awsReady);
            SetStepAvailable(nativeStep, !localSelected || localValidated);
            SetStepAvailable(localCluster, localValidated);
            RefreshLocal(serverReady, webReady);
            SetStepAvailable(packageStep, awsReady && serverReady);
            bool infrastructureReady = awsReady && terraformReady;
            SetStepAvailable(startStep, infrastructureReady);
            SetStepAvailable(deployStep, infrastructureReady);
            SetStepAvailable(teardownStep, infrastructureReady);
            deployBuild.SetEnabled(packaged);
            deployStatus.text = !awsReady ? "Validate AWS to enable deployment." :
                !terraformReady ? "Validate Terraform to enable deployment." :
                !packaged ? "Containerize your server for the selected build folder." : "";
            awsStatus.text = awsReady ? "AWS verified" : "";
            terraformStatus.text = terraformReady ? "Configuration valid" : "";
            bool linuxInstalled = HasLinuxServerSupport();
            buildLinux.SetEnabled(linuxInstalled);
            linuxStatus.text = linuxInstalled ? "Installed" : "Required";
            linuxStatus.EnableInClassList("command-error", !linuxInstalled);
            containerize.SetEnabled(dockerReady);
            dockerStatus.text = dockerReady ? "Linux engine ready" : "Validate Docker";
            runtimeStatus.text = runtimeReady ? "Runtime preflight passed" : "";
            buildStatus.text = serverReady && webReady ? "Server and Web ready" : serverReady ? "Server ready" : webReady ? "Web ready" : "";
            packageStatus.text = packaged ? (webReady ? "Server and Web packaged" : "Server packaged") : "";
            commandStatus.text = cidrLookup != null ? "Looking up public IPv4..." :
                idle ? result ?? "Ready" : "Running " + running;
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
            string target = localSelected ? (webRunning && activeHost != Loopback ? LocalUrl : null) : joinUrl;
            var image = localSelected ? localQr : qrImage;
            if (!string.Equals(renderedUrl, target, StringComparison.Ordinal))
            {
                DestroyQr();
                renderedUrl = target;
                if (Uri.TryCreate(target, UriKind.Absolute, out var url) &&
                    (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps))
                {
                    const int border = 4;
                    var code = QrCode.EncodeText(target, QrCode.Ecc.Medium);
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
                    image.style.width = displaySize;
                    image.style.height = displaySize;
                    image.image = qrTexture;
                }
            }
            image.style.display = qrTexture == null ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private void DestroyQr()
        {
            if (qrImage != null) qrImage.image = null;
            if (localQr != null) localQr.image = null;
            if (qrTexture != null) DestroyImmediate(qrTexture);
            qrTexture = null;
            renderedUrl = null;
        }
    }
}
