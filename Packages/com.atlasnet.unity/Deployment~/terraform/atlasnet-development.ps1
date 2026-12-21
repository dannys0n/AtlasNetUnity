#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Check','CheckAws','CheckTerraform','CheckDocker','CheckRuntime','Package','Plan','Start','PlanEdge','ApplyEdge','Deploy','ClusterStatus','Status','Logs','PlanStop','Stop')]
    [string]$Action,
    [string]$TerraformDirectory,
    [string]$AwsProfile = 'default',
    [string]$ApiCidr,
    [string]$RuntimeDirectory,
    [string]$ServerDirectory,
    [string]$WebDirectory,
    [string]$OutputDirectory,
    [string]$EdgeDirectory = $env:ATLASNET_EDGE_DIRECTORY,
    [ValidatePattern('^[a-z0-9][a-z0-9-]{0,60}$')][string]$PublishedTag,
    [ValidateRange(1,8)][int]$Workers = 4
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'native-command.ps1')
if (!$TerraformDirectory) { $TerraformDirectory = $PSScriptRoot }
$tf = [IO.Path]::GetFullPath($TerraformDirectory)
if ($Action -notin @('CheckAws','CheckDocker','CheckRuntime','Package') -and
    !(Test-Path -LiteralPath (Join-Path $tf 'main.tf') -PathType Leaf)) {
    throw "No Terraform configuration found in $tf"
}
$integration = Split-Path -Parent $PSScriptRoot
if (!$OutputDirectory) { $OutputDirectory = Join-Path $tf '.atlasnet-development' }
$out = [IO.Path]::GetFullPath($OutputDirectory)
if ($AwsProfile) { $env:TF_VAR_aws_profile = $AwsProfile }
$awsArguments = @('--region', 'us-east-2', '--no-cli-pager')
if ($AwsProfile) { $awsArguments += @('--profile', $AwsProfile) }
$tfArguments = @("-chdir=$tf")
if (!$EdgeDirectory) {
    $adjacentEdge = Join-Path $tf 'edge'
    $EdgeDirectory = if (Test-Path -LiteralPath (Join-Path $adjacentEdge 'main.tf') -PathType Leaf) {
        $adjacentEdge
    } else {
        Join-Path $PSScriptRoot 'edge'
    }
}
$edgeArguments = @("-chdir=$([IO.Path]::GetFullPath($EdgeDirectory))")
$kubeconfig = Join-Path $out 'kubeconfig'
$kubeArguments = @('--kubeconfig', $kubeconfig, '--context', 'atlasnet-development', '-n', 'atlasnet-soccer')
$releaseFile = Join-Path $out 'release.json'
$runtimeArtifacts = 'AtlasNetNode','AtlasNetShardWorker','AtlasNetUnityShard.so','AtlasNetSteamNetSock.so','libAtlasNetModule.so'

function Require-Tool([string]$Name) {
    if (!(Get-Command $Name -CommandType Application -ErrorAction SilentlyContinue)) { throw "Install $Name or add it to PATH." }
}

function Terraform-Output([string]$Name) {
    (Invoke-AtlasNetTool terraform @tfArguments output -raw $Name | Out-String).Trim()
}

function Save-InfrastructurePlan([bool]$Stopping) {
    if ($ApiCidr -notmatch '^\d{1,3}(\.\d{1,3}){3}/32$') { throw 'Enter the developer public IPv4 address with /32.' }
    try { $null = [ipaddress]($ApiCidr.Split('/')[0]) } catch { throw 'Invalid developer IPv4 address.' }
    Write-Output '> terraform init'
    Invoke-AtlasNetTool terraform @tfArguments init -input=false -no-color
    Write-Output '> terraform validate'
    Invoke-AtlasNetTool terraform @tfArguments validate -no-color
    $options = @()
    $filename = 'start.tfplan'
    if ($Stopping) {
        $filename = 'stop.tfplan'
        if ((Terraform-Output 'cluster_name') -ne 'atlasnet-soccer-eks') {
            throw 'The selected state is not the AtlasNet Soccer development stack.'
        }
        $targets = @(Invoke-AtlasNetTool terraform @tfArguments state list | Where-Object {
            $_ -notlike 'data.*' -and $_ -notin @('aws_ecr_repository.soccer', 'aws_efs_file_system.claims')
        })
        if (!$targets.Count) { throw 'No infrastructure to stop.' }
        $options += '-destroy'
        $options += @($targets | ForEach-Object { "-target=$_" })
    }
    $path = Join-Path $out $filename
    $metadata = "$path.context.json"
    foreach ($old in $path,$metadata) {
        if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old }
    }
    $account = Invoke-AtlasNetTool aws sts get-caller-identity @awsArguments --query Account --output text
    Write-Output "> terraform plan ($filename)"
    Invoke-AtlasNetTool terraform @tfArguments plan -input=false -no-color "-var=api_cidr=$ApiCidr" "-var=worker_count=$Workers" "-var=aws_profile=$AwsProfile" @options "-out=$path"
    @{terraform=$tf; account=$account} | ConvertTo-Json | Set-Content -LiteralPath $metadata -Encoding UTF8
}

function Apply-InfrastructurePlan([string]$Filename, [bool]$Stopping) {
    $path = Join-Path $out $Filename
    if (!(Test-Path -LiteralPath $path)) { throw 'Generate and review a Terraform plan first.' }
    $metadata = "$path.context.json"
    $context = Get-Content -LiteralPath $metadata -Raw | ConvertFrom-Json
    $account = Invoke-AtlasNetTool aws sts get-caller-identity @awsArguments --query Account --output text
    if ($context.terraform -ne $tf -or $context.account -ne $account) {
        throw 'The plan belongs to another Terraform directory or AWS account.'
    }
    $plan = Invoke-AtlasNetTool terraform @tfArguments show -json $path | ConvertFrom-Json
    if ($plan.variables.aws_profile.value -ne $AwsProfile -or $plan.variables.worker_count.value -ne $Workers -or
        $plan.variables.api_cidr.value -ne $ApiCidr) { throw 'Deployment settings changed. Generate a new plan.' }
    $changes = @($plan.resource_changes | Where-Object {$_.mode -eq 'managed'})
    if ($changes | Where-Object {
        ($Stopping -and $_.change.actions -contains 'create') -or
        ($_.change.actions -contains 'delete' -and $_.address -in @('aws_ecr_repository.soccer', 'aws_efs_file_system.claims'))
    }) { throw 'The plan would remove retained storage or create resources during shutdown.' }
    Write-Output "> terraform apply ($Filename)"
    Invoke-AtlasNetTool terraform @tfArguments apply -input=false -no-color $path
    Remove-Item -LiteralPath $path,$metadata
}

function Connect-Kubernetes {
    $cluster = Terraform-Output 'cluster_name'
    $stateRepository = Terraform-Output 'image_repository'
    $stateAccount = ($stateRepository -split '\.')[0]
    $stateArn = "arn:aws:eks:us-east-2:$($stateAccount):cluster/$cluster"
    $liveArn = Invoke-AtlasNetTool aws eks describe-cluster @awsArguments --name $cluster --query cluster.arn --output text
    if ($liveArn -ne $stateArn) { throw 'The selected credentials and Terraform state point at different EKS clusters.' }
    Invoke-AtlasNetTool aws eks update-kubeconfig @awsArguments --name $cluster --alias atlasnet-development --kubeconfig $kubeconfig
}

function Confirm-ClusterReady {
    Require-Tool kubectl
    Connect-Kubernetes
    Write-Output '> kubectl get --raw=/readyz'
    try {
        Invoke-AtlasNetTool kubectl @kubeArguments get --raw=/readyz --request-timeout=15s | Out-Null
    } catch {
        throw "Kubernetes readiness check failed. If the request timed out, use Start/Update EKS Cluster > Use my public IP, then review and apply the CIDR update. $($_.Exception.Message)"
    }
    Write-Output 'EKS cluster is ready.'
}

function Require-LinuxX64([string]$path) {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing Linux x64 artifact: $path" }
    $binary = [IO.File]::OpenRead($path)
    try {
        # ELF magic, 64-bit little-endian class and x86-64 machine.
        $header = [byte[]]::new(20)
        if ($binary.Read($header, 0, $header.Length) -ne $header.Length -or
            [BitConverter]::ToString($header, 0, 6) -ne '7F-45-4C-46-02-01' -or
            [BitConverter]::ToString($header, 18, 2) -ne '3E-00') {
            throw "Expected a Linux x64 ELF artifact: $path"
        }
    } finally {
        $binary.Dispose()
    }
}

function Resolve-AtlasNetRuntimeDirectory {
    if ([string]::IsNullOrWhiteSpace($RuntimeDirectory)) {
        throw 'Select the Linux AtlasNet binaries directory. Build or stage the Unity Linux runtime first.'
    }
    if (!(Test-Path -LiteralPath $RuntimeDirectory -PathType Container)) {
        throw "Linux AtlasNet binaries directory is missing: $RuntimeDirectory. Build or stage the Unity Linux runtime first."
    }
    (Resolve-Path -LiteralPath $RuntimeDirectory).Path
}

function Test-AtlasNetRuntime([string]$Runtime, [switch]$ForWeb) {
    Write-Output "AtlasNet runtime: $Runtime"
    foreach ($file in $runtimeArtifacts) { Require-LinuxX64 (Join-Path $Runtime $file) }

    # Inspect the config key in the Linux executable before paying the cost of a Docker build.
    # The image check below still executes the packaged node and verifies its CLI.
    $nodePath = Join-Path $Runtime 'AtlasNetNode'
    $node = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($nodePath))
    if (!$node.Contains('ingress-listeners')) {
        throw "AtlasNetNode at $nodePath lacks ingress-listeners. Select the Unity Linux runtime built from the current AtlasNet checkout."
    }
    if ($ForWeb) {
        $shardPath = Join-Path $Runtime 'AtlasNetUnityShard.so'
        $shard = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($shardPath))
        if (!$shard.Contains('UnityWebSocketBridge')) {
            throw "AtlasNetUnityShard.so at $shardPath lacks UnityWebSocketBridge. Select a WebSocket-capable Unity Linux runtime."
        }
    }
    Write-Output 'AtlasNet runtime preflight passed.'
}

function Confirm-AtlasNetRuntimeImage([string]$Image) {
    $help = Invoke-AtlasNetTool docker run --rm --network none --entrypoint /opt/atlasnet/AtlasNetNode $Image --help | Out-String
    if ($help -notmatch '(?m)^\s*--ingress-listeners\s') {
        throw 'The packaged AtlasNetNode does not support ingress-listeners. Select Linux AtlasNet binaries built from the current AtlasNet checkout, then containerize again.'
    }
}

function Read-BrowserEndpoint([string]$Origin) {
    if (!(Test-Path -LiteralPath (Join-Path $EdgeDirectory 'main.tf') -PathType Leaf)) { return }
    $outputs = Invoke-AtlasNetTool terraform @edgeArguments output -json | ConvertFrom-Json
    $url = $outputs.join_url.value
    if ($outputs.origin_hostname.value -eq $Origin -and $url -match '^https://[a-z0-9.-]+/$') { $url }
}

function Require-BrowserIngress {
    $outputs = Invoke-AtlasNetTool terraform @tfArguments output -json | ConvertFrom-Json
    if ($outputs.cloudfront_ingress_enabled.value -ne $true) {
        throw 'Apply the updated EKS infrastructure plan with CloudFront ingress enabled first.'
    }
    if (!(Test-Path -LiteralPath (Join-Path $EdgeDirectory 'main.tf') -PathType Leaf)) {
        throw "CloudFront Terraform configuration missing in $EdgeDirectory."
    }
}

function Get-EdgePlanContext {
    Require-BrowserIngress
    $origin = Terraform-Output 'join_dns'
    $repo = Terraform-Output 'image_repository'
    $account = Invoke-AtlasNetTool aws sts get-caller-identity @awsArguments --query Account --output text
    if (($repo -split '\.')[0] -ne $account -or $origin -notmatch '^[a-z0-9.-]+$') {
        throw 'The selected AWS credentials or load balancer do not match the EKS configuration.'
    }
    @{
        root = [IO.Path]::GetFullPath($EdgeDirectory)
        eks = $tf
        origin = $origin
        account = $account
        profile = $AwsProfile
    }
}

function Save-BrowserEndpointPlan {
    $context = Get-EdgePlanContext
    $path = Join-Path $out 'edge.tfplan'
    $metadata = "$path.context.json"
    foreach ($old in $path,$metadata) {
        if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old }
    }
    Write-Output '> terraform init (CloudFront)'
    Invoke-AtlasNetTool terraform @edgeArguments init -input=false -no-color
    Write-Output '> terraform plan (CloudFront)'
    Invoke-AtlasNetTool terraform @edgeArguments plan -input=false -no-color "-var=origin_hostname=$($context.origin)" "-var=aws_profile=$AwsProfile" "-var=aws_account_id=$($context.account)" "-out=$path"
    $context | ConvertTo-Json | Set-Content -LiteralPath $metadata -Encoding UTF8
}

function Apply-BrowserEndpointPlan {
    $context = Get-EdgePlanContext
    $path = Join-Path $out 'edge.tfplan'
    $metadata = "$path.context.json"
    if (!(Test-Path -LiteralPath $path) -or !(Test-Path -LiteralPath $metadata)) {
        throw 'Generate and review the CloudFront plan first.'
    }
    $saved = Get-Content -LiteralPath $metadata -Raw | ConvertFrom-Json
    foreach ($key in $context.Keys) {
        if ($saved.$key -ne $context[$key]) { throw 'The CloudFront deployment settings changed. Generate a new plan.' }
    }
    $plan = Invoke-AtlasNetTool terraform @edgeArguments show -json $path | ConvertFrom-Json
    if ($plan.variables.origin_hostname.value -ne $context.origin) { throw 'The CloudFront plan points to a different load balancer.' }
    foreach ($resource in $plan.resource_changes) {
        if ($resource.mode -ne 'managed' -or $resource.change.actions -contains 'no-op') { continue }
        if ($resource.address -ne 'aws_cloudfront_distribution.soccer' -or $resource.change.actions -contains 'delete') {
            throw 'The CloudFront plan would remove, replace, or change an unrelated resource.'
        }
    }
    Write-Output '> terraform apply (CloudFront)'
    Invoke-AtlasNetTool terraform @edgeArguments apply -input=false -no-color $path
    Remove-Item -LiteralPath $path,$metadata
    $url = Read-BrowserEndpoint $context.origin
    if (!$url) { throw 'CloudFront did not return a public HTTPS join URL for this load balancer.' }
    Write-Output 'Public browser endpoint ready. Deploy the browser build before sharing it.'
}

function Test-AwsAccess {
    Require-Tool aws
    Write-Output '> aws sts get-caller-identity'
    Invoke-AtlasNetTool aws sts get-caller-identity @awsArguments --query '{Account:Account, Arn:Arn}' --output table
}

function Test-TerraformConfiguration {
    Require-Tool terraform
    Invoke-AtlasNetTool terraform version
    Write-Output '> terraform init -backend=false'
    Invoke-AtlasNetTool terraform @tfArguments init -backend=false -input=false -no-color
    Write-Output '> terraform validate'
    Invoke-AtlasNetTool terraform @tfArguments validate -no-color
}

if ($Action -notin @('Package','CheckAws','CheckTerraform','CheckDocker','CheckRuntime','Check')) {
    Require-Tool terraform
    Require-Tool aws
    New-Item -ItemType Directory -Path $out -Force | Out-Null
}
function Test-DockerEngine {
    Require-Tool docker
    Write-Output '> docker info --format {{.OSType}}'
    $engine = Invoke-AtlasNetTool docker info --format '{{.OSType}}'
    if ($engine -ne 'linux') {
        throw 'Start Docker and switch to a Linux container engine.'
    }
    Write-Output 'Docker is running with Linux containers.'
}

switch ($Action) {
    'CheckAws' { Test-AwsAccess }
    'CheckTerraform' { Test-TerraformConfiguration }
    'CheckDocker' { Test-DockerEngine }
    'CheckRuntime' {
        $runtime = Resolve-AtlasNetRuntimeDirectory
        Test-AtlasNetRuntime $runtime -ForWeb:(![string]::IsNullOrWhiteSpace($WebDirectory))
    }
    'Check' {
        Test-AwsAccess
        Test-TerraformConfiguration
    }
    'Package' {
        $runtime = Resolve-AtlasNetRuntimeDirectory
        $includeWeb = ![string]::IsNullOrWhiteSpace($WebDirectory)
        Test-AtlasNetRuntime $runtime -ForWeb:$includeWeb
        Test-DockerEngine
        New-Item -ItemType Directory -Path $out -Force | Out-Null
        $server = (Resolve-Path -LiteralPath $ServerDirectory).Path
        if ($includeWeb) {
            $web = (Resolve-Path -LiteralPath $WebDirectory).Path
            if (!(Test-Path -LiteralPath (Join-Path $web 'index.html') -PathType Leaf)) { throw 'Build the Web client first.' }
        }

        Require-LinuxX64 (Join-Path $server 'AtlasNetServer.x86_64')
        if (!(Test-Path -LiteralPath (Join-Path $server 'AtlasNetServer_Data') -PathType Container)) { throw 'Build the Linux Dedicated Server first.' }

        $tag = "dev-$([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmssfff'))"
        $stage = Join-Path $out $tag
        $stageRuntime = Join-Path $stage 'runtime'
        $stageUnity = Join-Path $stageRuntime 'unity'
        New-Item -ItemType Directory -Path $stageUnity | Out-Null
        try {
            foreach ($file in $runtimeArtifacts) { Copy-Item -LiteralPath (Join-Path $runtime $file) -Destination $stageRuntime }
            Get-ChildItem -LiteralPath $server | Copy-Item -Destination $stageUnity -Recurse
            $compose = Join-Path $integration 'compose'
            Invoke-AtlasNetTool docker build --platform linux/amd64 --provenance=false -f (Join-Path $compose 'Dockerfile') -t "atlasnet-dev-node:$tag" $stage
            Confirm-AtlasNetRuntimeImage "atlasnet-dev-node:$tag"
            if ($includeWeb) {
                Invoke-AtlasNetTool docker build --platform linux/amd64 --provenance=false -f (Join-Path $compose 'WebSocket.Dockerfile') -t "atlasnet-dev-websocket:$tag" $compose
                Invoke-AtlasNetTool docker build --platform linux/amd64 --provenance=false --build-context "tooling=$compose" -f (Join-Path $compose 'Web.Dockerfile') -t "atlasnet-dev-web:$tag" $web
            }
            @{tag=$tag; includeWeb=$includeWeb} | ConvertTo-Json | Set-Content -LiteralPath $releaseFile
            Write-Output "Packaged $tag"
        } finally {
            if ((Split-Path -Parent (Resolve-Path -LiteralPath $stage).Path) -eq $out) {
                Remove-Item -LiteralPath $stage -Recurse -Force
            }
        }
    }
    'Plan' { Save-InfrastructurePlan $false }
    'Start' {
        Require-Tool kubectl
        Apply-InfrastructurePlan 'start.tfplan' $false
        Write-Output 'Terraform applied the EKS infrastructure changes. Checking Kubernetes API access.'
        Confirm-ClusterReady
    }
    'ClusterStatus' { Confirm-ClusterReady }
    'PlanEdge' { Save-BrowserEndpointPlan }
    'ApplyEdge' { Apply-BrowserEndpointPlan }
    'PlanStop' { Save-InfrastructurePlan $true }
    'Stop' { Apply-InfrastructurePlan 'stop.tfplan' $true }
    'Deploy' {
        Require-Tool kubectl
        $repo = Terraform-Output 'image_repository'
        $account = Invoke-AtlasNetTool aws sts get-caller-identity @awsArguments --query Account --output text
        if (($repo -split '\.')[0] -ne $account) {
            throw 'The image repository in Terraform state belongs to another AWS account.'
        }
        Confirm-ClusterReady

        $tag = $PublishedTag
        $includeWeb = $true
        if (!$PublishedTag) {
            Require-Tool docker
            if (!(Test-Path -LiteralPath $releaseFile)) { throw 'Package a release first or supply a published tag.' }
            $release = Get-Content -LiteralPath $releaseFile -Raw | ConvertFrom-Json
            if ($release.tag -notmatch '^dev-\d{8}-\d{9}$') { throw 'Package a release first.' }
            $tag = $release.tag
            # Older releases always packaged all three images.
            $includeWeb = $release.includeWeb -ne $false
        }
        if ($includeWeb) {
            Require-BrowserIngress
            $browser = Read-BrowserEndpoint (Terraform-Output 'join_dns')
            if (!$browser) { throw 'Under Upload and Deploy to EKS > Browser endpoint (Web builds), click Publish browser endpoint and confirm Publish.' }
        }
        $kinds = if ($includeWeb) { @('node','websocket','web') } else { @('node') }
        if (!$PublishedTag) {
            foreach ($kind in $kinds) {
                Invoke-AtlasNetTool docker image inspect "atlasnet-dev-$($kind):$tag" --format '{{.Id}}'
            }
            Confirm-AtlasNetRuntimeImage "atlasnet-dev-node:$tag"
            $registry = ($repo -split '/')[0]
            $auth = Invoke-AtlasNetTool aws ecr get-authorization-token @awsArguments --query 'authorizationData[0].authorizationToken' --output text
            $dockerConfig = Join-Path ([IO.Path]::GetTempPath()) ('atlasnet-ecr-' + [guid]::NewGuid().ToString('n'))
            $dockerHost = Invoke-AtlasNetTool docker context inspect --format '{{.Endpoints.docker.Host}}'
            $previousHost = $env:DOCKER_HOST
            $config = Join-Path $dockerConfig 'config.json'
            New-Item -ItemType Directory -Path $dockerConfig | Out-Null
            try {
                if (!$previousHost) { $env:DOCKER_HOST = $dockerHost }
                [IO.File]::WriteAllText($config, (@{auths=@{$registry=@{auth=$auth}}} | ConvertTo-Json -Depth 5))
                foreach ($kind in $kinds) {
                    $image = "$($repo):$kind-$tag"
                    Invoke-AtlasNetTool docker tag "atlasnet-dev-$($kind):$tag" $image
                    Invoke-AtlasNetTool docker --config $dockerConfig push $image
                }
            } finally {
                $env:DOCKER_HOST = $previousHost
                if (Test-Path -LiteralPath $config) { Remove-Item -LiteralPath $config -Force }
                Remove-Item -LiteralPath $dockerConfig
            }
        } else {
            foreach ($kind in 'node','websocket','web') {
                Invoke-AtlasNetTool aws ecr describe-images @awsArguments --repository-name ($repo -split '/',2)[1] --image-ids "imageTag=$kind-$tag" --query 'imageDetails[0].imageDigest' --output text
            }
        }
        Write-Output "> Kubernetes rollout ($tag)"
        & (Join-Path $PSScriptRoot 'deploy-workloads.ps1') -TerraformDirectory $tf -Kubeconfig $kubeconfig -Context atlasnet-development -ImageTag $tag -Workers $Workers -OutputDirectory $out -NativeOnly:(!$includeWeb) -SuppressBrowserUrl
        if ($includeWeb) { Write-Output "Browser: $browser" }
    }
    'Status' {
        Require-Tool kubectl
        Connect-Kubernetes
        Invoke-AtlasNetTool kubectl @kubeArguments get 'nodes,pods,services' -o wide --request-timeout=15s
        $available = Invoke-AtlasNetTool kubectl @kubeArguments get deployment soccer-web --ignore-not-found -o 'jsonpath={.status.availableReplicas}'
        $controller = Invoke-AtlasNetTool kubectl @kubeArguments get deployment atlasnet-controller --ignore-not-found -o 'jsonpath={.status.availableReplicas}'
        if ([int]$controller -gt 0) {
            $hostname = Terraform-Output 'join_dns'
            Write-Output "Native UDP: $($hostname):5919"
            if ([int]$available -gt 0) {
                $url = Read-BrowserEndpoint $hostname
                if ($url) { Write-Output "Browser: $url" }
            }
        }
    }
    'Logs' {
        Require-Tool kubectl
        Connect-Kubernetes
        $logFile = Join-Path $out ("shards-$([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')).log")
        Invoke-AtlasNetTool kubectl @kubeArguments logs deployment/atlasnet-controller -c atlasnet --tail=250 |
            Tee-Object -FilePath $logFile
        Invoke-AtlasNetTool kubectl @kubeArguments logs -l app=atlasnet-worker -c atlasnet --prefix --tail=200 --max-log-requests=8 |
            Tee-Object -FilePath $logFile -Append
        Write-Output "Saved logs to $logFile"
    }
}
