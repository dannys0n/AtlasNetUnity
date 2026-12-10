# Keep native exit codes fatal without interpreting the native command's flags.
function Invoke-AtlasNetTool {
    $tool = $args[0]
    $toolArguments = @($args | Select-Object -Skip 1)
    if ($PSVersionTable.PSVersion.Major -lt 7) {
        # Windows PowerShell's native binder otherwise drops the quotes in
        # Terraform resource instances such as resource["name"].
        $toolArguments = @($toolArguments | ForEach-Object {
            if ($_ -is [string]) { $_.Replace('"', '\"') } else { $_ }
        })
    }
    & $tool @toolArguments
    if ($LASTEXITCODE -ne 0) {
        throw "$tool failed with exit code $LASTEXITCODE."
    }
}
