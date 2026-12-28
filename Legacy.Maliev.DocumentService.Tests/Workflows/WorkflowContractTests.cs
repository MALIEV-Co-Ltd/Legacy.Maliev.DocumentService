using System.Text.RegularExpressions;

using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Legacy.Maliev.DocumentService.Tests.Workflows;

public sealed class WorkflowContractTests
{
    private static readonly string Workflow = File.ReadAllText(FindRepositoryFile(".github", "workflows", "_build-and-test.yml"));
    private static readonly string ApiProject = File.ReadAllText(
        FindRepositoryFile("Legacy.Maliev.DocumentService.Api", "Legacy.Maliev.DocumentService.Api.csproj"));

    private static void BuildAndTest_RejectsPreviousDownloadArtifactPin()
    {
        var previousPin = Workflow.Replace("actions/download-artifact@9000827ccba6bdab643e8b6fd33ac0654aef8333", "actions/download-artifact@d3f86a106a0bac45b974a628896c90dbdf5c8093", StringComparison.Ordinal);
        Assert.NotEqual(Workflow, previousPin);
        Assert.Throws<InvalidOperationException>(() => WorkflowContractValidator.Validate(previousPin));

        var priorReleasePin = Workflow.Replace("actions/download-artifact@9000827ccba6bdab643e8b6fd33ac0654aef8333", "actions/download-artifact@3e5f45b2cfb9172054b4087a40e8e0b5a5461e7c", StringComparison.Ordinal);
        Assert.NotEqual(Workflow, priorReleasePin);
        Assert.Throws<InvalidOperationException>(() => WorkflowContractValidator.Validate(priorReleasePin));
    }

    [Fact]
    public void BuildAndTest_RejectsPreviousUploadArtifactPin()
    {
        var previousPin = Workflow.Replace("actions/upload-artifact@cf430e030ddbb5b0abf93d22962f4752f3646cd9", "actions/upload-artifact@ea165f8d65b6e75b540449e92b4886f43607fa02", StringComparison.Ordinal);
        Assert.NotEqual(Workflow, previousPin);
        Assert.Throws<InvalidOperationException>(() => WorkflowContractValidator.Validate(previousPin));

        var previousReleasePin = Workflow.Replace("actions/upload-artifact@cf430e030ddbb5b0abf93d22962f4752f3646cd9", "actions/upload-artifact@043fb46d1a93c77aae656e7c1c64a875d1fc6a0a", StringComparison.Ordinal);
        Assert.NotEqual(Workflow, previousReleasePin);
        Assert.Throws<InvalidOperationException>(() => WorkflowContractValidator.Validate(previousReleasePin));
    }

    [Fact]
    public void BuildAndTest_SatisfiesStructuralContract()
    {
        BuildAndTest_RejectsPreviousDownloadArtifactPin();
        WorkflowContractValidator.Validate(Workflow);
        AssertMutationRejected("    needs: contract-proof\n", string.Empty);
        AssertMutationRejected("./.github/workflows/receipt-amount-evidence.yml", "./.github/workflows/ci-main.yml");
        AssertMutationRejected("receipt-amount-evidence-${{ env.DOCUMENT_SOURCE_SHA }}", "receipt-amount-evidence-main");
        AssertMutationRejected("runner-results contract-proof/receipt-evidence", "runner-results");
    }

    [Fact]
    public void BuildAndTest_RejectsMissingCoverageCollection()
    {
        AssertMutationRejected("      VSTestCollect: XPlat Code Coverage\n", string.Empty);
    }

    [Fact]
    public void BuildAndTest_RejectsEvidenceOnlyOnSuccess()
    {
        AssertMutationRejected("        if: always()", "        if: success()");
    }

    [Fact]
    public void GatedImagePublish_UsesTheValidatedImmutableDependencyCommits()
    {
        var validation = new YamlStream();
        validation.Load(new StringReader(Workflow));
        var validationRoot = Assert.IsType<YamlMappingNode>(Assert.Single(validation.Documents).RootNode);
        var validationJobs = Assert.IsType<YamlMappingNode>(ReadNode(validationRoot, "jobs"));
        var validate = Assert.IsType<YamlMappingNode>(ReadNode(validationJobs, "validate"));
        var steps = Assert.IsType<YamlSequenceNode>(ReadNode(validate, "steps"));
        var serviceDefaultsCheckout = Assert.IsType<YamlMappingNode>(steps.Children[1]);
        var compatibilityCheckout = Assert.IsType<YamlMappingNode>(steps.Children[2]);
        var serviceDefaultsRef = ReadScalar(Assert.IsType<YamlMappingNode>(ReadNode(serviceDefaultsCheckout, "with")), "ref");
        var compatibilityRef = ReadScalar(Assert.IsType<YamlMappingNode>(ReadNode(compatibilityCheckout, "with")), "ref");

        var source = File.ReadAllText(FindRepositoryFile(".github", "workflows", "publish-image.yml"));
        var publication = new YamlStream();
        publication.Load(new StringReader(source));
        var publicationRoot = Assert.IsType<YamlMappingNode>(Assert.Single(publication.Documents).RootNode);
        var publicationJobs = Assert.IsType<YamlMappingNode>(ReadNode(publicationRoot, "jobs"));
        var publish = Assert.IsType<YamlMappingNode>(ReadNode(publicationJobs, "publish"));
        Assert.Equal(
            "MALIEV-Co-Ltd/Legacy.Maliev.Workflows/.github/workflows/publish-image.yml@28d3458675cfd743a0f1bc758ff8f79d757e0868",
            ReadScalar(publish, "uses"));
        var inputs = Assert.IsType<YamlMappingNode>(ReadNode(publish, "with"));

        Assert.Matches("^[0-9a-f]{40}$", serviceDefaultsRef);
        Assert.Matches("^[0-9a-f]{40}$", compatibilityRef);
        Assert.Equal(serviceDefaultsRef, ReadScalar(inputs, "legacy-service-defaults-ref"));
        Assert.Equal(compatibilityRef, ReadScalar(inputs, "compatibility-contracts-ref"));
    }

    [Fact]
    public void DependabotConfiguration_GroupsOnlyCompatibleUpdatesWithinQueueLimits()
    {
        var source = File.ReadAllText(FindRepositoryFile(".github", "dependabot.yml"));
        var yaml = new YamlStream();
        yaml.Load(new StringReader(source));

        var root = Assert.IsType<YamlMappingNode>(Assert.Single(yaml.Documents).RootNode);
        var updates = Assert.IsType<YamlSequenceNode>(ReadNode(root, "updates"));
        var expectedLimits = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["nuget"] = "10",
            ["docker"] = "5",
            ["github-actions"] = "5",
        };

        Assert.Equal(expectedLimits.Count, updates.Children.Count);
        foreach (var updateNode in updates.Children)
        {
            var update = Assert.IsType<YamlMappingNode>(updateNode);
            var ecosystem = ReadScalar(update, "package-ecosystem");
            Assert.Equal(expectedLimits[ecosystem], ReadScalar(update, "open-pull-requests-limit"));

            var groups = Assert.IsType<YamlMappingNode>(ReadNode(update, "groups"));
            var compatible = Assert.IsType<YamlMappingNode>(Assert.Single(groups.Children).Value);
            var patterns = Assert.IsType<YamlSequenceNode>(ReadNode(compatible, "patterns"));
            Assert.Equal(["*"], patterns.Children.Select(Assert.IsType<YamlScalarNode>).Select(node => node.Value));

            var updateTypes = Assert.IsType<YamlSequenceNode>(ReadNode(compatible, "update-types"));
            Assert.Equal(
                ["minor", "patch"],
                updateTypes.Children.Select(Assert.IsType<YamlScalarNode>).Select(node => node.Value));
            Assert.DoesNotContain(updateTypes.Children, node => Assert.IsType<YamlScalarNode>(node).Value == "major");
        }
    }

    [Fact]
    public void DependabotConfiguration_ScansOnlyIndependentlyResolvableProjectDirectories()
    {
        var source = File.ReadAllText(FindRepositoryFile(".github", "dependabot.yml"));
        var yaml = new YamlStream();
        yaml.Load(new StringReader(source));

        var root = Assert.IsType<YamlMappingNode>(Assert.Single(yaml.Documents).RootNode);
        var updates = Assert.IsType<YamlSequenceNode>(ReadNode(root, "updates"));
        var nuget = updates.Children
            .Select(Assert.IsType<YamlMappingNode>)
            .Single(update => ReadScalar(update, "package-ecosystem") == "nuget");
        var directories = Assert.IsType<YamlSequenceNode>(ReadNode(nuget, "directories"));

        Assert.Equal(
            [
                "/Legacy.Maliev.DocumentService.Application",
                "/Legacy.Maliev.DocumentService.Domain",
                "/Legacy.Maliev.DocumentService.Rendering",
            ],
            directories.Children.Select(Assert.IsType<YamlScalarNode>).Select(node => node.Value));
        Assert.False(nuget.Children.ContainsKey(new YamlScalarNode("directory")));
        Assert.False(nuget.Children.ContainsKey(new YamlScalarNode("exclude-paths")));
    }

    [Fact]
    public void DependabotConfiguration_RejectsKnownIncompatibleQuestPdfReleases()
    {
        var source = File.ReadAllText(FindRepositoryFile(".github", "dependabot.yml"));
        var yaml = new YamlStream();
        yaml.Load(new StringReader(source));

        var root = Assert.IsType<YamlMappingNode>(Assert.Single(yaml.Documents).RootNode);
        var updates = Assert.IsType<YamlSequenceNode>(ReadNode(root, "updates"));
        var nuget = updates.Children
            .Select(Assert.IsType<YamlMappingNode>)
            .Single(update => ReadScalar(update, "package-ecosystem") == "nuget");
        var ignored = Assert.IsType<YamlSequenceNode>(ReadNode(nuget, "ignore"));
        var rules = ignored.Children.Select(Assert.IsType<YamlMappingNode>).ToArray();

        Assert.Equal(
            ["Legacy.Maliev.ServiceDefaults", "Legacy.Maliev.CompatibilityContracts", "QuestPDF"],
            rules.Select(rule => ReadScalar(rule, "dependency-name")));
        var questPdf = rules.Single(rule => ReadScalar(rule, "dependency-name") == "QuestPDF");
        var versions = Assert.IsType<YamlSequenceNode>(ReadNode(questPdf, "versions"));
        Assert.Equal(
            ["2026.7.2", "2026.7.3", "2026.8.0"],
            versions.Children.Select(Assert.IsType<YamlScalarNode>).Select(node => node.Value));
    }

    [Fact]
    public void BuildAndTest_RejectsSharedActionMainWithPinnedShaComment()
    {
        AssertMutationRejected(
            "MALIEV-Co-Ltd/Legacy.Maliev.Workflows/actions/dotnet-validate@e3a6093324a24968876782153286f52db8b29fd8",
            "MALIEV-Co-Ltd/Legacy.Maliev.Workflows/actions/dotnet-validate@main # e3a6093324a24968876782153286f52db8b29fd8");
    }

    [Fact]
    public void BuildAndTest_RejectsCommentedDependencySha()
    {
        AssertMutationRejected(
            "ref: f025e7afba55d0643f501d6e4431da6d11b570e7",
            "ref: main # f025e7afba55d0643f501d6e4431da6d11b570e7");
    }

    [Theory]
    [InlineData("          dotnet-version: 10.0.x\n")]
    [InlineData("          dotnet-version: 11.0.100\n")]
    [InlineData("          dotnet-version: |-\n            10.0.x\n            11.0.100\n")]
    [InlineData("          dotnet-version: |-\n            10.0.405\n            11.0.x\n")]
    [InlineData("          dotnet-version: |-\n            10.0.405\n            11.0.100\n            12.0.x\n")]
    [InlineData("          dotnet-version: 11.0.x\n")]
    [InlineData("")]
    public void BuildAndTest_RejectsUnexpectedSdkVersion(string replacement)
    {
        AssertMutationRejected("          dotnet-version: |-\n            10.0.405\n            11.0.100\n", replacement);
    }

    [Fact]
    public void BuildAndTest_RejectsRemovedEffectiveSdkAssertion()
    {
        AssertMutationRejected("test \"$(dotnet --version)\" = 11.0.100 && python3", "python3");
    }

    [Fact]
    public void ApiProject_UsesOnlyLegacyServiceDefaults()
    {
        Assert.Contains("Legacy.Maliev.ServiceDefaults", ApiProject, StringComparison.Ordinal);
        Assert.DoesNotContain("Maliev.Aspire\\Maliev.Aspire.ServiceDefaults", ApiProject, StringComparison.Ordinal);
        Assert.DoesNotContain("Include=\"Maliev.Aspire.ServiceDefaults\"", ApiProject, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildAndTest_RejectsJobPermissionEscalation()
    {
        AssertMutationRejected(
            "  validate:\n    name: validate",
            "  validate:\n    permissions:\n      contents: write\n    name: validate");
    }

    [Fact]
    public void BuildAndTest_RejectsSecretReferenceAnywhere()
    {
        var mutated = $"{Workflow}\n# ${{{{ secrets.X }}}}\n";

        Assert.Throws<InvalidOperationException>(() => WorkflowContractValidator.Validate(mutated));
    }

    [Theory]
    [InlineData("${{secrets.X}}")]
    [InlineData("${{ secrets['X'] }}")]
    public void BuildAndTest_RejectsSecretExpressionInJobEnvironment(string expression)
    {
        AssertMutationRejected(
            "    env:\n      MalievWorkspaceRoot: ${{ github.workspace }}/.dependencies",
            $"    env:\n      MalievWorkspaceRoot: ${{{{ github.workspace }}}}/.dependencies\n      REVIEW_TOKEN: {expression}");
    }

    [Fact]
    public void BuildAndTest_RejectsWhitespaceObfuscatedRestoreCommand()
    {
        AssertMutationRejected(
            "          solution: Legacy.Maliev.DocumentService.slnx",
            "          solution: Legacy.Maliev.DocumentService.slnx\n      - run: dotnet  restore Legacy.Maliev.DocumentService.slnx");
    }

    [Fact]
    public void BuildAndTest_RejectsMissingLocalDependencyOptIn()
    {
        AssertMutationRejected(
            "          use-local-maliev-dependencies: 'true'\n",
            string.Empty);
    }

    [Fact]
    public void BuildAndTest_RejectsReservedGitHubActionsOverride()
    {
        AssertMutationRejected(
            "          use-local-maliev-dependencies: 'true'\n",
            "          use-local-maliev-dependencies: 'true'\n        env:\n          GITHUB_ACTIONS: 'false'\n");
    }

    [Fact]
    public void BuildAndTest_RejectsPrivateCleanupOnSuccessOnly()
    {
        AssertMutationRejected("always() && github.event_name", "success() && github.event_name");
    }

    [Fact]
    public void BuildAndTest_RejectsPrivateCleanupAgainstAnotherRepository()
    {
        AssertMutationRejected("github.repository == 'MALIEV-Co-Ltd/Legacy.Maliev.DocumentService'", "github.repository == 'Untrusted/Other'");
    }

    [Fact]
    public void BuildAndTest_RejectsUnreviewedPrivateCleanupCommand()
    {
        AssertMutationRejected("-Phase Cleanup -RepositoryRoot", "-Phase PreTest -RepositoryRoot");
    }

    private static void AssertMutationRejected(string original, string replacement)
    {
        Assert.Contains(original, Workflow, StringComparison.Ordinal);
        var mutated = Workflow.Replace(original, replacement, StringComparison.Ordinal);

        Assert.Throws<InvalidOperationException>(() => WorkflowContractValidator.Validate(mutated));
    }

    private static string FindRepositoryFile(params string[] segments)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            var candidate = Path.Combine([directory.FullName, .. segments]);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not find repository file '{Path.Combine(segments)}'.");
    }

    private static YamlNode ReadNode(YamlMappingNode mapping, string key) => mapping.Children
        .Single(pair => Assert.IsType<YamlScalarNode>(pair.Key).Value == key)
        .Value;

    private static string ReadScalar(YamlMappingNode mapping, string key) =>
        Assert.IsType<YamlScalarNode>(ReadNode(mapping, key)).Value
        ?? throw new InvalidDataException($"Expected a non-null scalar value for '{key}'.");
}

internal static partial class WorkflowContractValidator
{
    private const string CheckoutAction = "actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1";
    private const string SharedValidationAction = "MALIEV-Co-Ltd/Legacy.Maliev.Workflows/actions/dotnet-validate@e3a6093324a24968876782153286f52db8b29fd8";

    public static void Validate(string workflow)
    {
        if (SecretExpression().IsMatch(workflow))
        {
            throw new InvalidOperationException("Workflow must not reference secrets.");
        }

        var yaml = new YamlStream();
        try
        {
            yaml.Load(new StringReader(workflow));
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException("Workflow must be valid YAML.", exception);
        }

        if (yaml.Documents.Count != 1 || yaml.Documents[0].RootNode is not YamlMappingNode root)
        {
            throw new InvalidOperationException("Workflow must contain exactly one mapping document.");
        }

        var workflowPermissions = RequireExactReadOnlyPermissions(RequireMapping(root, "permissions"), "workflow");
        var jobs = RequireMapping(root, "jobs");
        if (jobs.Children.Count != 2)
        {
            throw new InvalidOperationException("Workflow must define only validation and the approved contract-proof job.");
        }

        var proofJob = RequireMapping(jobs, "contract-proof");
        if (proofJob.Children.Count != 1)
        {
            throw new InvalidOperationException("Contract proof must use only the owned reusable workflow.");
        }
        RequireScalarValue(proofJob, "uses", "./.github/workflows/receipt-amount-evidence.yml");
        var validateJob = RequireMapping(jobs, "validate");
        RequireScalarValue(validateJob, "needs", "contract-proof");
        var jobPermissionsNode = GetOptional(validateJob, "permissions");
        var effectiveJobPermissions = jobPermissionsNode is null
            ? workflowPermissions
            : RequireExactReadOnlyPermissions(RequireMapping(jobPermissionsNode, "jobs.validate.permissions"), "validate job");
        if (!effectiveJobPermissions.SequenceEqual(workflowPermissions, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("Validate job permissions must not differ from workflow permissions.");
        }

        RequireScalarValue(validateJob, "name", "validate");
        RejectDuplicatedValidationActionsAndCommands(jobs);

        var steps = RequireSequence(validateJob, "steps");
        if (steps.Children.Count != 8)
        {
            throw new InvalidOperationException("Validate job must contain four validation, three evidence and one bounded cleanup step.");
        }

        var environment = RequireMapping(validateJob, "env");
        if (environment.Children.Count != 5)
        {
            throw new InvalidOperationException("Validate environment must contain only dependency root and evidence properties.");
        }

        RequireScalarValue(environment, "MalievWorkspaceRoot", "${{ github.workspace }}/.dependencies");
        RequireScalarValue(environment, "VSTestCollect", "XPlat Code Coverage");
        RequireScalarValue(environment, "VSTestLogger", "trx");
        RequireScalarValue(environment, "VSTestResultsDirectory", "${{ github.workspace }}/runner-results");

        RequireScalarValue(environment, "DOCUMENT_SOURCE_SHA", "${{ github.event.pull_request.head.sha || github.sha }}");
        ValidateStep(steps.Children[4],
            "actions/download-artifact@9000827ccba6bdab643e8b6fd33ac0654aef8333",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["name"] = "receipt-amount-evidence-${{ env.DOCUMENT_SOURCE_SHA }}",
                ["path"] = "contract-proof",
            });
        var gate = RequireMapping(steps.Children[5], "coverage gate");
        if (gate.Children.Count != 2)
        {
            throw new InvalidOperationException("Coverage gate must contain only name and run.");
        }

        RequireScalarValue(gate, "name", "Gate owned production coverage");
        RequireScalarValue(gate, "run", "test \"$(dotnet --version)\" = 11.0.100 && python3 scripts/verify-runner-coverage.py runner-results contract-proof/receipt-evidence");
        var cleanup = RequireMapping(steps.Children[6], "private diagnostics cleanup");
        if (cleanup.Children.Count != 4)
        {
            throw new InvalidOperationException("Cleanup must contain exactly name, if, shell and run.");
        }
        RequireScalarValue(cleanup, "name", "Clean owned private Document diagnostics");
        RequireScalarValue(cleanup, "if", "always() && github.event_name == 'pull_request' && github.repository == 'MALIEV-Co-Ltd/Legacy.Maliev.DocumentService'");
        RequireScalarValue(cleanup, "shell", "pwsh");
        RequireScalarValue(cleanup, "run", "$privatePath = Join-Path $env:RUNNER_TEMP \"document-provenance-Legacy.Maliev.DocumentService.Tests-$env:GITHUB_RUN_ID-$env:GITHUB_RUN_ATTEMPT\"\n"
            + "& ./Legacy.Maliev.DocumentService.Tests/Evidence/Capture-DocumentCollectorProvenance.ps1 -Phase Cleanup -RepositoryRoot $env:GITHUB_WORKSPACE -PrivateDiagnosticDirectory $privatePath");
        var evidence = RequireMapping(steps.Children[7], "evidence upload");
        if (evidence.Children.Count != 4)
        {
            throw new InvalidOperationException("Evidence upload must contain exactly name, if, uses and with.");
        }

        RequireScalarValue(evidence, "name", "Preserve validation evidence");
        RequireScalarValue(evidence, "if", "always()");
        RequireScalarValue(evidence, "uses", "actions/upload-artifact@cf430e030ddbb5b0abf93d22962f4752f3646cd9");
        var evidenceInputs = RequireMapping(evidence, "with");
        if (evidenceInputs.Children.Count != 4)
        {
            throw new InvalidOperationException("Evidence upload must have exactly four bounded inputs.");
        }

        RequireScalarValue(evidenceInputs, "name", "document-validation-${{ github.sha }}");
        RequireScalarValue(evidenceInputs, "path", "runner-results\n"
            + "Legacy.Maliev.DocumentService.Api/bin/Release/net11.0/Legacy.Maliev.DocumentService.Api.dll\n"
            + "Legacy.Maliev.DocumentService.Api/bin/Release/net11.0/Legacy.Maliev.DocumentService.Api.pdb\n"
            + "Legacy.Maliev.DocumentService.Application/bin/Release/net11.0/Legacy.Maliev.DocumentService.Application.dll\n"
            + "Legacy.Maliev.DocumentService.Application/bin/Release/net11.0/Legacy.Maliev.DocumentService.Application.pdb\n"
            + "Legacy.Maliev.DocumentService.Tests/bin/Release/net11.0/Legacy.Maliev.DocumentService.Application.dll\n"
            + "Legacy.Maliev.DocumentService.Tests/bin/Release/net11.0/Legacy.Maliev.DocumentService.Api.dll");
        RequireScalarValue(evidenceInputs, "if-no-files-found", "warn");
        RequireScalarValue(evidenceInputs, "retention-days", "7");

        ValidateStep(
            steps.Children[0],
            CheckoutAction,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ref"] = "${{ github.event.pull_request.head.sha || github.sha }}",
                ["persist-credentials"] = "false",
            });
        ValidateStep(
            steps.Children[1],
            CheckoutAction,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["repository"] = "MALIEV-Co-Ltd/Legacy.Maliev.ServiceDefaults",
                ["ref"] = "f025e7afba55d0643f501d6e4431da6d11b570e7",
                ["path"] = ".dependencies/Legacy.Maliev.ServiceDefaults",
                ["persist-credentials"] = "false",
            });
        ValidateStep(
            steps.Children[2],
            CheckoutAction,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["repository"] = "MALIEV-Co-Ltd/Legacy.Maliev.CompatibilityContracts",
                ["ref"] = "78e48ffc4ee000df0510cba5e7c7a3c4c4d539d7",
                ["path"] = ".dependencies/Legacy.Maliev.CompatibilityContracts",
                ["persist-credentials"] = "false",
            });
        ValidateStep(
            steps.Children[3],
            SharedValidationAction,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["solution"] = "Legacy.Maliev.DocumentService.slnx",
                ["dotnet-version"] = "10.0.405\n11.0.100",
                ["use-local-maliev-dependencies"] = "true",
            });
    }

    private static IReadOnlyList<string> RequireExactReadOnlyPermissions(YamlMappingNode permissions, string scope)
    {
        if (permissions.Children.Count != 1)
        {
            throw new InvalidOperationException($"{scope} permissions must contain only contents: read.");
        }

        RequireScalarValue(permissions, "contents", "read");
        return ["contents:read"];
    }

    private static void ValidateStep(
        YamlNode node,
        string expectedAction,
        IReadOnlyDictionary<string, string> expectedInputs)
    {
        var step = RequireMapping(node, "workflow step");
        var allowedKeys = new HashSet<string>(["name", "uses", "with"], StringComparer.Ordinal);

        var actualKeys = step.Children.Keys.Select(RequireScalar).ToHashSet(StringComparer.Ordinal);
        if (!actualKeys.SetEquals(allowedKeys))
        {
            throw new InvalidOperationException("Each workflow step must contain exactly name, uses, and with.");
        }

        var name = RequireScalar(GetRequired(step, "name"));
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("Workflow step name must not be empty.");
        }

        RequireScalarValue(step, "uses", expectedAction);
        var inputs = RequireMapping(step, "with");
        if (inputs.Children.Count != expectedInputs.Count)
        {
            throw new InvalidOperationException($"Action {expectedAction} has an unexpected input count.");
        }

        foreach (var expectedInput in expectedInputs)
        {
            RequireScalarValue(inputs, expectedInput.Key, expectedInput.Value);
        }

        var environment = GetOptional(step, "env");
        if (environment is not null)
        {
            throw new InvalidOperationException("Workflow action steps must not override reserved environment variables.");
        }

        if (expectedInputs.ContainsKey("use-local-maliev-dependencies"))
        {
            var useLocalDependencies = GetRequired(inputs, "use-local-maliev-dependencies") as YamlScalarNode;
            if (useLocalDependencies?.Style != ScalarStyle.SingleQuoted)
            {
                throw new InvalidOperationException("use-local-maliev-dependencies must use the single-quoted string value 'true'.");
            }
        }
    }

    private static void RejectDuplicatedValidationActionsAndCommands(YamlMappingNode jobs)
    {
        foreach (var jobNode in jobs.Children.Values.OfType<YamlMappingNode>())
        {
            var stepsNode = GetOptional(jobNode, "steps");
            if (stepsNode is not YamlSequenceNode steps)
            {
                continue;
            }

            foreach (var stepNode in steps.Children.OfType<YamlMappingNode>())
            {
                if (GetOptional(stepNode, "uses") is YamlScalarNode usesNode)
                {
                    var action = usesNode.Value ?? string.Empty;
                    if (action.StartsWith("actions/setup-dotnet@", StringComparison.OrdinalIgnoreCase)
                        || action.StartsWith("actions/cache@", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException($"Caller duplicates shared action {action}.");
                    }
                }

                if (GetOptional(stepNode, "run") is YamlScalarNode runNode)
                {
                    RejectDuplicatedDotNetCommand(runNode.Value ?? string.Empty);
                }
            }
        }
    }

    private static void RejectDuplicatedDotNetCommand(string command)
    {
        var tokens = command
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(token => token.Trim('"', '\'', ';', '&', '|').ToLowerInvariant())
            .Where(token => token.Length > 0)
            .ToArray();

        for (var index = 0; index < tokens.Length - 1; index++)
        {
            if (!string.Equals(tokens[index], "dotnet", StringComparison.Ordinal))
            {
                continue;
            }

            var verb = tokens[index + 1];
            if (verb is "restore" or "build" or "test" or "format" or "list"
                || tokens[(index + 1)..].Any(token => token is "audit" or "--vulnerable"))
            {
                throw new InvalidOperationException($"Caller duplicates shared dotnet validation command: {verb}.");
            }
        }
    }

    private static YamlMappingNode RequireMapping(YamlMappingNode parent, string key) =>
        RequireMapping(GetRequired(parent, key), key);

    private static YamlMappingNode RequireMapping(YamlNode node, string description)
    {
        return node as YamlMappingNode
            ?? throw new InvalidOperationException($"{description} must be a mapping.");
    }

    private static YamlSequenceNode RequireSequence(YamlMappingNode parent, string key)
    {
        return GetRequired(parent, key) as YamlSequenceNode
            ?? throw new InvalidOperationException($"{key} must be a sequence.");
    }

    private static void RequireScalarValue(YamlMappingNode parent, string key, string expected)
    {
        var actual = RequireScalar(GetRequired(parent, key));
        if (!string.Equals(actual, expected, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{key} must equal '{expected}', but was '{actual}'.");
        }
    }

    private static string RequireScalar(YamlNode node)
    {
        return (node as YamlScalarNode)?.Value
            ?? throw new InvalidOperationException("Expected a scalar YAML value.");
    }

    private static YamlNode GetRequired(YamlMappingNode parent, string key)
    {
        return GetOptional(parent, key)
            ?? throw new InvalidOperationException($"Missing required YAML key '{key}'.");
    }

    private static YamlNode? GetOptional(YamlMappingNode parent, string key)
    {
        foreach (var child in parent.Children)
        {
            if (child.Key is YamlScalarNode scalar && string.Equals(scalar.Value, key, StringComparison.Ordinal))
            {
                return child.Value;
            }
        }

        return null;
    }

    [GeneratedRegex(@"\$\{\{\s*secrets\s*(?:\.|\[)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretExpression();
}
