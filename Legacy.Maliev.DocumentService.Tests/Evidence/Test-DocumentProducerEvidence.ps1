# Synthetic controls for the observer and its receipt reader. No live processes or trace output.
function Test-DocumentProducerEnvelope {
    $prefix = 'TpTrace Information: 0 : 42, 1, 2026/10/06, 18:00:00.000, 1, datacollector.dll, '
    $message = '[coverlet]CoverletCoverageDataCollector: SessionStart received'
    $encode = { param($value) [Text.Encoding]::UTF8.GetBytes($value + [char]10) }
    $valid = @(($prefix + $message), ($prefix.Replace('Information','Verbose') + 'unrelated'))
    $details = @{}
    $ids = @(Get-DocumentProducerDiagnosticProcessIds (& $encode ($valid -join [char]10)) $details)
    if (($ids -join ',') -cne '42,42' -or $details.Count) { throw 'Valid collector envelope changed.' }

    $cases = @(
        @(($prefix.Replace('Information','Warning') + $message), 'warning', 'expected', 'positive', 'relevant'),
        @(($prefix.Replace('Information','Error') + 'unrelated'), 'error', 'expected', 'positive', 'other'),
        @(($prefix.Replace('Information','information') + 'Instrumented module: withheld'), 'other', 'expected', 'positive', 'relevant'),
        @(($prefix.Replace('42,','0,') + $message), 'information', 'expected', 'invalid', 'relevant'),
        @(($prefix.Replace('42,','042,') + 'other'), 'information', 'expected', 'invalid', 'other'),
        @(($prefix.Replace('42,','-,') + 'other'), 'information', 'expected', 'invalid', 'other'),
        @(($prefix.Replace('18:','x:') + 'other'), 'information', 'unexpected', 'positive', 'other'),
        @('unrelated, datacollector.dll, withheld', 'unknown', 'unexpected', 'unknown', 'other')
    )
    foreach ($case in $cases) {
        $details = @{}
        $refused = $false
        try { Get-DocumentProducerDiagnosticProcessIds (& $encode $case[0]) $details | Out-Null }
        catch { $refused = (Get-DocumentProducerRefusalCategory $_.Exception.Message) -ceq 'diagnostic-envelope-grammar' }
        if (-not $refused -or $details.Count -ne 1) { throw 'Collector envelope refusal missing.' }
        $receipt = [ordered]@{
            status='capture-refused'; observationStage='diagnostic-envelope'
            refusalCategory='diagnostic-envelope-grammar'; envelope=$details.envelope
        }
        $shape = Read-DocumentEnvelopeRefusal ($receipt | ConvertTo-Json | ConvertFrom-Json)
        if ($shape.Count -ne 4 -or $shape.severity -cne $case[1] -or $shape.header -cne $case[2] -or
            $shape.processField -cne $case[3] -or $shape.messageFamily -cne $case[4]) {
            throw 'Collector envelope shape mismatch.'
        }
    }
    foreach ($change in @(@{status='mapped-snapshot'}, @{observationStage='managed-launcher'}, @{refusalCategory='none'},
                           @{envelope=@{severity='unknown'}}, @{envelope=($details.envelope + @{extra='withheld'})})) {
        $altered = $receipt | ConvertTo-Json | ConvertFrom-Json
        foreach ($key in $change.Keys) { $altered.$key = $change[$key] }
        $refused = $false
        try { Read-DocumentEnvelopeRefusal ($altered | ConvertTo-Json | ConvertFrom-Json) | Out-Null }
        catch { $refused = $_.Exception.Message -ceq 'Invalid producer envelope classification.' }
        if (-not $refused) { throw 'Inconsistent envelope receipt accepted.' }
    }
    foreach ($invalid in @(
        @{severity='warning'; header='expected'; processField='unknown'; messageFamily='other'},
        @{severity='unknown'; header='expected'; processField='unknown'; messageFamily='other'},
        @{severity='verbose'; header='expected'; processField='positive'; messageFamily='other'},
        @{severity='information'; header='expected'; processField='positive'; messageFamily='relevant'},
        @{severity='unknown'; header='unexpected'; processField='unknown'; messageFamily='withheld'}
    )) {
        $receipt.envelope = $invalid
        $refused = $false
        try { Read-DocumentEnvelopeRefusal ($receipt | ConvertTo-Json | ConvertFrom-Json) | Out-Null }
        catch { $refused = $_.Exception.Message -ceq 'Invalid producer envelope classification.' }
        if (-not $refused) { throw 'Impossible envelope refusal accepted.' }
    }
    $receipt.Remove('envelope')
    $state = Read-DocumentProducerState ($receipt | ConvertTo-Json | ConvertFrom-Json)
    if ($state.Count -ne 3 -or $state.refusalCategory -cne 'diagnostic-envelope-grammar') {
        throw 'Historical refusal lost.'
    }
    foreach ($key in @('status','observationStage','refusalCategory')) {
        $altered = $receipt | ConvertTo-Json | ConvertFrom-Json
        $altered.$key = $altered.$key + [char]0x00ad
        $refused = $false
        try { Read-DocumentProducerState $altered | Out-Null }
        catch { $refused = $_.Exception.Message -ceq 'Producer structural categories invalid.' }
        if (-not $refused) { throw 'Noncanonical producer classification accepted.' }
    }
    Write-Host '[document-producer] Envelope controls passed.'
}

function Test-DocumentProducerLauncher {
    $encode = { param([string[]]$Parts) [Text.Encoding]::UTF8.GetBytes(($Parts -join [char]0) + [char]0) }
    $root = '/synthetic/sdk'
    foreach ($profile in @('10.0.401','11.0.100')) {
        $folder = "$root/sdk/$profile"
        $config = @('--runtimeconfig', "$folder/datacollector.runtimeconfig.json")
        $deps = @('--depsfile', "$folder/datacollector.deps.json")
        $entry = "$folder/datacollector.dll"
        $hostArgs = @("$root/dotnet", 'exec')
        foreach ($options in @(@(), $config, $deps, ($config + $deps))) {
            $command = & $encode ($hostArgs + $options + $entry)
            $parsed = $null
            try { $parsed = ConvertFrom-DocumentProducerCommand $command $root $profile }
            catch {
                if ($profile -ceq '11.0.100' -and $options.Count -lt 4 -and
                    $_.Exception.Message -ceq 'Unexpected producer launcher options.') { continue }
                throw 'Supported producer launcher refused.'
            }
            if (($profile -ceq '11.0.100' -and $options.Count -lt 4) -or $parsed.sdkVersion -cne $profile -or
                $parsed.entryPoint -cne $entry -or $parsed.sdkDirectory -cne $folder -or
                $parsed.launcherOptions.exec -ne $true -or
                $parsed.launcherOptions.runtimeConfig -ne ($options -ccontains '--runtimeconfig') -or
                $parsed.launcherOptions.depsFile -ne ($options -ccontains '--depsfile')) {
                throw 'Producer launcher scope mismatch.'
            }
        }
    }
    $pair = $hostArgs + $config + $deps + $entry
    $valid = & $encode ($pair + 'opaque')
    $invalid = @(
        (& $encode ($hostArgs + $deps + $config + $entry)),
        (& $encode ($hostArgs + $config + $config + $entry)),
        (& $encode ($hostArgs + $config + $deps + $entry.Replace('11.0.100','10.0.401'))),
        (& $encode ($hostArgs + $config + '--depsfile' + $deps[1].Replace('11.0.100','10.0.401') + $entry)),
        (& $encode ($hostArgs + '--RuntimeConfig' + $config[1] + $deps + $entry)),
        (& $encode ($hostArgs + '' + $config + $deps + $entry)),
        (& $encode ($hostArgs + $config + $deps + 'unknown' + $entry)),
        (& $encode ($pair + (@('tail') * 58))),
        ($valid[0..($valid.Length-2)]),
        ([byte[]]::new(16385))
    )
    foreach ($command in $invalid) {
        $refused = $false
        try { ConvertFrom-DocumentProducerCommand $command $root '11.0.100' | Out-Null } catch { $refused = $true }
        if (-not $refused) { throw 'Unexpected SDK 11 launcher accepted.' }
    }
    Write-Host '[document-producer] Versioned launcher controls passed.'
}

function Test-DocumentProducerSanitization {
    $lines = @(
        'TpTrace Information: 0 : 12345, 67, 2026/10/06, 18:00:00.000, 8910, datacollector.dll, [coverlet]CoverletCoverageDataCollector: SessionStart received',
        'TpTrace Verbose: 0 : 12346, 68, 2026/10/06, 18:00:01.000, 8911, datacollector.dll, [coverlet]CoverletCoverageDataCollector: SessionEnd received'
    )
    $ids = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $trace = Read-DocumentCollectorTrace -Lines $lines -ExpectedTestModule '/synthetic/tests.dll' -ExpectedApplicationModule '/synthetic/app.dll' -ModuleBindings @{} -PrivateProcessIds $ids
    if ($ids.Count -ne 2 -or -not $ids.Contains('12345') -or -not $ids.Contains('12346') -or
        $trace.events.Count -ne 2 -or $trace.schemaVersion -ne 4 -or $trace.evidenceComplete -or $trace.rawDiagnosticsExported) {
        throw 'Private collector association changed.'
    }
    if (($trace | ConvertTo-Json -Depth 12) -match 'processId|threadId|timestamp|monotonicCounter|12345|12346|2026/10/06') {
        throw 'Private collector information exported.'
    }
    Write-Host '[document-producer] Private trace join controls passed.'
}

function Test-DocumentProducerReceipt {
    foreach ($version in @('10.0.401','11.0.100')) {
        $valid = @{
            processId = '42310'; startTicks = '2786012'; processRole = 'datacollector.dll'
            sdkVersion = $version; sdkScope = "DOTNET_ROOT/sdk/$version"
            launcherOptions = @{ exec=$true; runtimeConfig=$true; depsFile=$true }
            sameProcessEpochVerified=$true; sameUserIdVerified=$true
            launcherExecutablePathVerified=$true; mappedInodeDeviceBindingVerified=$true
            executionAttributed=$false
        }
        $process = $valid | ConvertTo-Json | ConvertFrom-Json
        $safe = Read-DocumentProducerProcess $process $version
        if ($safe.ContainsKey('processId') -or $safe.ContainsKey('startTicks') -or $safe.executionAttributed -or
            $safe.sdkVersion -cne $version -or $safe.sdkScope -cne $valid.sdkScope -or
            -not $safe.launcherOptions.exec -or -not $safe.launcherOptions.depsFile -or -not $safe.launcherOptions.runtimeConfig) {
            throw 'Producer receipt projection changed.'
        }
    }
    $badOptions = @(
        @{exec=$true;runtimeConfig=$false;depsFile=$true},
        @{exec=$true;runtimeConfig=$true;depsFile=$false},
        @{exec=$true;runtimeConfig='true';depsFile=$true},
        @{exec=$false;runtimeConfig=$true;depsFile=$true}
    )
    $changes = @(
        @{sdkVersion='10.0.401'; sdkScope='DOTNET_ROOT/sdk/10.0.401'},
        @{sdkScope='DOTNET_ROOT/sdk/10.0.401'}, @{processId='0'}, @{startTicks='-1'},
        @{sameProcessEpochVerified='true'}, @{sameUserIdVerified=1}, @{mappedInodeDeviceBindingVerified=$false},
        @{launcherExecutablePathVerified=@($true)}, @{executionAttributed=$true}, @{processRole='dotnet'}
    )
    foreach ($options in $badOptions) { $changes += @{launcherOptions=$options} }
    foreach ($change in $changes) {
        $altered = $valid | ConvertTo-Json | ConvertFrom-Json
        foreach ($key in $change.Keys) { $altered.$key = $change[$key] }
        $refused = $false
        try { Read-DocumentProducerProcess ($altered | ConvertTo-Json | ConvertFrom-Json) '11.0.100' | Out-Null }
        catch { $refused = $_.Exception.Message -ceq 'Producer process receipt invalid.' }
        if (-not $refused) { throw 'Inconsistent producer receipt accepted.' }
    }
    Write-Host '[document-producer] Process receipt controls passed.'
}

# Additional offline check for a matching Linux x64 SDK. No collector is launched.
function Test-DocumentSdkProfile([string]$DotnetRoot) {
    $folder = Join-Path $DotnetRoot 'sdk/11.0.100'
    $modules = foreach ($module in $documentProducerNames) {
        $path = Join-Path $folder $module
        @{ module=$module; extension='dll'; mapped=$true; artifact=$module
           bytes=([IO.FileInfo]::new($path)).Length; sha256=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
    }
    $total = 0L
    $proof = Read-DocumentSdk11Inventory $DotnetRoot $modules ([ref]$total)
    if ($proof.presentFiles -ne 62 -or $proof.absentResources -ne 26 -or $proof.absentSymbols -ne 5 -or
        $proof.resourceLoadVerified -or $total -ne 5065779) {
        throw 'Unexpected installed SDK evidence.'
    }
    foreach ($change in @(@{mapped=$false}, @{sha256=$modules[1].sha256}, @{bytes=1}, @{module=$modules[1].module})) {
        $altered = $modules | ConvertTo-Json | ConvertFrom-Json
        foreach ($key in $change.Keys) { $altered[0].$key = $change[$key] }
        $refused = $false
        try { Read-DocumentSdk11Inventory $DotnetRoot $altered ([ref]$total) | Out-Null }
        catch { $refused = $_.Exception.Message -ceq 'Producer SDK inventory mismatch.' }
        if (-not $refused) { throw 'Inconsistent SDK snapshot accepted.' }
    }
    Write-Host '[document-producer] Offline SDK inventory controls passed.'
}
