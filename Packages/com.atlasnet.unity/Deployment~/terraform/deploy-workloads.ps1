[CmdletBinding()]
param(
    [string]$TerraformDirectory,
    [string]$Kubeconfig,
    [string]$Context = 'eks-atlasnet-soccer',
    [ValidatePattern('^[a-z0-9][a-z0-9-]{0,60}$')][string]$ImageTag,
    [ValidateRange(1,8)][int]$Workers = 4,
    [string]$OutputDirectory,
    [switch]$NativeOnly,
    [switch]$SuppressBrowserUrl
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'native-command.ps1')
if (!$TerraformDirectory) { $TerraformDirectory = $PSScriptRoot }
if (!$OutputDirectory) { $OutputDirectory = $PSScriptRoot }
$namespace = 'atlasnet-soccer'
$kube = @('--context', $Context)
if ($Kubeconfig) { $kube += @('--kubeconfig', $Kubeconfig) }
$tfCommand = "-chdir=$TerraformDirectory"
$nodeTag = if ($ImageTag) { "node-$ImageTag" } else { 'node-a21cbf50' }
$webTag = if ($ImageTag) { "web-$ImageTag" } else { 'web-a21cbf50' }
$websocketTag = if ($ImageTag) { "websocket-$ImageTag" } else { 'websocket-a21cbf50' }

Push-Location $OutputDirectory
try {
    $repository = Invoke-AtlasNetTool terraform $tfCommand output -raw image_repository
    $fileSystem = Invoke-AtlasNetTool terraform $tfCommand output -raw claim_file_system
    if (!$Kubeconfig) {
        $awsProfile = if ($env:TF_VAR_aws_profile) { $env:TF_VAR_aws_profile } else { 'atlasnet-dev' }
        $cluster = Invoke-AtlasNetTool terraform $tfCommand output -raw cluster_name
        Invoke-AtlasNetTool aws eks update-kubeconfig --profile $awsProfile --region us-east-2 --name $cluster --alias $Context
    }

    $manifest = Get-Content (Join-Path $PSScriptRoot "workloads.base.yaml") -Raw
    if ($NativeOnly) {
        $manifest = $manifest -replace '(?ms)^[ \t]*# browser-only:start\r?\n.*?^[ \t]*# browser-only:end\r?\n', ''
    }
    $manifest = $manifest.Replace('atlasnet-soccer-kind:local', "${repository}:$nodeTag")
    $manifest = $manifest.Replace('atlasnet-soccer-websocket-kind:local', "${repository}:$websocketTag")
    $manifest = $manifest.Replace('atlasnet-soccer-web-kind:local', "${repository}:$webTag")
    $manifest = $manifest.Replace('atlasnet-soccer-qr-web:local', "${repository}:$webTag")
    $manifest = $manifest.Replace('imagePullPolicy: Never', 'imagePullPolicy: IfNotPresent')
    $manifest = $manifest -replace '(?m)^      nodeSelector:\r?\n        node-role\.kubernetes\.io/control-plane: ""\r?\n      tolerations:\r?\n        - .*NoSchedule\}\r?\n', ''
    $manifest = $manifest.Replace('hostPath: {path: /atlasnet-claims, type: Directory}', 'persistentVolumeClaim: {claimName: soccer-claims}')
    $claim = if ($ImageTag) { "eks-ball-$ImageTag" } else { 'eks-ball' }
    $manifest = $manifest.Replace('value: /claims/ball}', "value: /claims/$claim}")
    $manifest = $manifest.Replace('desired_count: 4', "desired_count: $Workers")
    $manifest = $manifest.Replace('replicas: 4', "replicas: $Workers")

    @"
apiVersion: v1
kind: PersistentVolume
metadata:
  name: atlasnet-soccer-claims
spec:
  capacity: {storage: 1Gi}
  accessModes: [ReadWriteMany]
  persistentVolumeReclaimPolicy: Retain
  storageClassName: ""
  csi:
    driver: efs.csi.aws.com
    volumeHandle: $fileSystem
---
apiVersion: v1
kind: PersistentVolumeClaim
metadata:
  name: soccer-claims
  namespace: $namespace
spec:
  accessModes: [ReadWriteMany]
  storageClassName: ""
  volumeName: atlasnet-soccer-claims
  resources:
    requests: {storage: 1Gi}
"@ | Set-Content claims.generated.yaml

    $manifest | Set-Content workloads.generated.yaml
    Invoke-AtlasNetTool kubectl @kube apply -f workloads.generated.yaml -f claims.generated.yaml
    Invoke-AtlasNetTool kubectl @kube -n $namespace rollout status deploy/atlasnet-controller --timeout=300s
    Invoke-AtlasNetTool kubectl @kube -n $namespace rollout status deploy/atlasnet-worker --timeout=300s
    if ($NativeOnly) {
        Invoke-AtlasNetTool kubectl @kube -n $namespace delete deployment/soccer-web service/soccer-web --ignore-not-found
    } else {
        Invoke-AtlasNetTool kubectl @kube -n $namespace rollout status deploy/soccer-web --timeout=180s
    }
    Invoke-AtlasNetTool kubectl @kube -n $namespace get pods -o wide
    $deadline = [DateTime]::UtcNow.AddSeconds(120)
    do {
        $regions = Invoke-AtlasNetTool kubectl @kube -n $namespace logs deploy/atlasnet-controller -c atlasnet --tail=160 |
            Select-String 'installed .* with [1-9][0-9]* regions'
        if ($regions) { break }
        if ([DateTime]::UtcNow -ge $deadline) { throw 'Pods are available, but the AtlasNet controller has not published a playable region.' }
        Start-Sleep -Seconds 3
    } while ($true)
    $regions[-1].Line
    $dns = Invoke-AtlasNetTool terraform $tfCommand output -raw join_dns
    if (!$NativeOnly -and !$SuppressBrowserUrl) { Write-Output "Browser: http://${dns}:8094/?host=${dns}&port=5921" }
    Write-Output "Native UDP: ${dns}:5919"
} finally {
    Pop-Location
}
