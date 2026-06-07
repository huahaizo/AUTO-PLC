﻿using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace AUTO_PLC
{
    internal sealed class LocalToolRouter
    {
        private const string ProjectFilePathPattern = @"[A-Za-z]:\\[^\\/:*?""<>|\r\n，,。；;\s]+(?:\\[^\\/:*?""<>|\r\n，,。；;\s]+)*?\.ap\d+";
        private const string FolderPathPattern = @"[A-Za-z]:\\[^\\/:*?""<>|\r\n，,。；;\s]+(?:\\[^\\/:*?""<>|\r\n，,。；;\s]+)*";

        private readonly AutoPlcSettings settings;
        private readonly TiaAutomationService tiaService;

        public LocalToolRouter(AutoPlcSettings settings)
        {
            this.settings = settings ?? new AutoPlcSettings();
            tiaService = new TiaAutomationService(this.settings.StartTiaWithUserInterface);
        }

        public Task<LocalToolResult> ExecuteAsync(ToolCallDecision decision, string userText, DeepSeekClient client)
        {
            return ExecuteAsync(decision, userText, client, CancellationToken.None);
        }

        public async Task<LocalToolResult> ExecuteAsync(ToolCallDecision decision, string userText, DeepSeekClient client, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (decision == null || decision.Action != "use_tool")
            {
                return new LocalToolResult { Handled = false, Message = string.Empty };
            }

            NormalizeToolDecision(decision, userText);

            if (decision.ToolName == "add_scl_program")
            {
                return await AddSclProgramAsync(decision, userText, client, cancellationToken).ConfigureAwait(false);
            }

            if (decision.ToolName == "create_project_and_add_scl_program")
            {
                FixCreateProjectArguments(decision, userText);
                return await CreateProjectAndAddProgramAsync(decision, userText, client, cancellationToken).ConfigureAwait(false);
            }

            if (decision.ToolName == "add_plc_to_project")
            {
                FixPlcArguments(decision, userText);
                return await Task.Run(() => AddPlcToProject(decision, userText), cancellationToken).ConfigureAwait(false);
            }

            if (decision.ToolName == "create_tia_project")
            {
                FixCreateProjectArguments(decision, userText);
                return await Task.Run(() => CreateTiaProject(decision), cancellationToken).ConfigureAwait(false);
            }

            if (decision.ToolName == "add_tag_table")
            {
                return await Task.Run(() => AddTagTable(decision), cancellationToken).ConfigureAwait(false);
            }

            return new LocalToolResult { Handled = false, Message = "Unknown tool: " + decision.ToolName };
        }

        public static string[] GetToolNames()
        {
            return new[]
            {
                "create_tia_project - 新建博图 V17 项目",
                "add_plc_to_project - 向已有项目添加 PLC",
                "add_tag_table - 添加 PLC 变量表",
                "add_scl_program - 在已有项目中添加 SCL 程序并编译",
                "create_project_and_add_scl_program - 新建项目并添加程序"
            };
        }

        public static bool TryCreateDirectPlcDecision(string userText, string selectedProjectPath, out ToolCallDecision decision)
        {
            decision = null;
            if (string.IsNullOrWhiteSpace(userText))
            {
                return false;
            }

            bool hasFixedPlcFields = ContainsAny(userText, "CPU 类型标识", "CPU类型标识", "TypeIdentifier")
                && ContainsAny(userText, "PLC 名称", "PLC名称")
                && (ContainsAny(userText, "PLC IP 地址", "PLC IP", "IP 地址") || userText.IndexOf("IP", StringComparison.OrdinalIgnoreCase) >= 0);
            bool asksForPlc = LooksLikePlcCreateRequest(userText);
            if (!hasFixedPlcFields && !asksForPlc)
            {
                return false;
            }

            var directDecision = new ToolCallDecision
            {
                Action = "use_tool",
                ToolName = "add_plc_to_project"
            };

            if (!string.IsNullOrWhiteSpace(selectedProjectPath))
            {
                directDecision.ProjectPath = selectedProjectPath;
            }

            FixPlcArguments(directDecision, userText);
            if (string.IsNullOrWhiteSpace(directDecision.ProjectPath) && !string.IsNullOrWhiteSpace(selectedProjectPath))
            {
                directDecision.ProjectPath = selectedProjectPath;
            }

            if (string.IsNullOrWhiteSpace(directDecision.CpuTypeIdentifier))
            {
                return false;
            }

            decision = directDecision;
            return true;
        }

        private static void NormalizeToolDecision(ToolCallDecision decision, string userText)
        {
            if (LooksLikePlcCreateRequest(userText) && (!LooksLikeNewProjectRequest(userText) || HasCpuTypeIdentifier(userText)))
            {
                decision.ToolName = "add_plc_to_project";
                FixPlcArguments(decision, userText);
                return;
            }

            if (LooksLikeNewProjectRequest(userText))
            {
                bool createProjectOnly = !LooksLikePlcCreateRequest(userText) &&
                    !HasCpuTypeIdentifier(userText) &&
                    !LooksLikeProgramRequest(userText) &&
                    string.IsNullOrWhiteSpace(decision.ProgramRequirement);
                if (LooksLikeProgramRequest(userText) || !string.IsNullOrWhiteSpace(decision.ProgramRequirement))
                {
                    decision.ToolName = "create_project_and_add_scl_program";
                }
                else
                {
                    decision.ToolName = "create_tia_project";
                }

                FixCreateProjectArguments(decision, userText);
                if (createProjectOnly)
                {
                    decision.CpuTypeIdentifier = null;
                    decision.CpuName = null;
                    decision.CpuIpAddress = null;
                }
                return;
            }

            if (IsExistingProjectProgramRequest(userText))
            {
                decision.ToolName = "add_scl_program";
                FixProgramArguments(decision, userText);
                if (string.IsNullOrWhiteSpace(decision.ProgramRequirement))
                {
                    decision.ProgramRequirement = userText;
                }
                return;
            }

            if (decision.ToolName == "create_tia_project" &&
                (LooksLikeProgramRequest(userText) || !string.IsNullOrWhiteSpace(decision.ProgramRequirement)))
            {
                decision.ToolName = "create_project_and_add_scl_program";
            }
        }

        private LocalToolResult CreateTiaProject(ToolCallDecision decision)
        {
            string projectDirectory;
            string projectName;
            ResolveProjectDirectoryAndName(decision, out projectDirectory, out projectName);
            decision.CpuTypeIdentifier = NormalizeOrderNumber(decision.CpuTypeIdentifier);
            if (!string.IsNullOrWhiteSpace(decision.CpuTypeIdentifier) && !IsValidCpuTypeIdentifier(decision.CpuTypeIdentifier))
            {
                return InvalidCpuTypeResult(decision.CpuTypeIdentifier);
            }

            string log;
            try
            {
                log = tiaService.CreateProject(projectDirectory, projectName, decision.CpuTypeIdentifier, decision.CpuName, decision.CpuIpAddress);
            }
            catch (InvalidOperationException ex)
            {
                return Handled("未完成：新建博图项目失败。" + Environment.NewLine + ex.Message);
            }
            string projectPath = ExtractSavedProjectPath(log);
            if (string.IsNullOrWhiteSpace(projectPath))
            {
                projectPath = Path.Combine(projectDirectory, projectName, projectName + ".ap17");
            }

            LocalToolResult result = Handled("已完成：新建博图 V17 项目。" + Environment.NewLine +
                "项目名称：" + projectName + Environment.NewLine +
                "保存位置：" + projectDirectory + BuildPlcSummarySuffix(decision));
            result.ProjectPath = projectPath;
            return result;
        }

        private LocalToolResult AddPlcToProject(ToolCallDecision decision, string userText)
        {
            if (string.IsNullOrWhiteSpace(decision.ProjectPath))
            {
                decision.ProjectPath = ResolveProjectFilePath(decision.ProjectDirectory);
            }

            if (string.IsNullOrWhiteSpace(decision.ProjectPath))
            {
                return Handled("需要先选择或说明博图项目文件，例如 D:\\桌面\\cs\\ali\\ali.ap17。");
            }

            if (string.IsNullOrWhiteSpace(decision.CpuTypeIdentifier))
            {
                return Handled("需要 PLC 的 CPU 类型标识，请点击左侧“自动化”选好型号后一键复制。");
            }
            string strictTypeIdentifier = ExtractCpuTypeIdentifier(userText);
            if (!string.IsNullOrWhiteSpace(strictTypeIdentifier))
            {
                decision.CpuTypeIdentifier = strictTypeIdentifier;
            }
            decision.CpuTypeIdentifier = NormalizeOrderNumber(decision.CpuTypeIdentifier);
            if (!IsValidCpuTypeIdentifier(decision.CpuTypeIdentifier))
            {
                return InvalidCpuTypeResult(decision.CpuTypeIdentifier);
            }

            try
            {
                tiaService.AddPlcToProject(decision.ProjectPath, decision.CpuTypeIdentifier, decision.CpuName, decision.CpuIpAddress);
            }
            catch (InvalidOperationException ex)
            {
                return Handled("未完成：PLC 添加失败。" + Environment.NewLine + ex.Message);
            }
            LocalToolResult result = Handled("已完成：PLC 已添加到博图项目。" + Environment.NewLine +
                "项目：" + decision.ProjectPath +
                BuildPlcSummarySuffix(decision));
            result.ProjectPath = decision.ProjectPath;
            return result;
        }

        private async Task<LocalToolResult> CreateProjectAndAddProgramAsync(ToolCallDecision decision, string userText, DeepSeekClient client, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string projectDirectory;
            string projectName;
            ResolveProjectDirectoryAndName(decision, out projectDirectory, out projectName);
            decision.CpuTypeIdentifier = NormalizeOrderNumber(decision.CpuTypeIdentifier);
            if (!string.IsNullOrWhiteSpace(decision.CpuTypeIdentifier) && !IsValidCpuTypeIdentifier(decision.CpuTypeIdentifier))
            {
                return InvalidCpuTypeResult(decision.CpuTypeIdentifier);
            }

            string createLog;
            try
            {
                createLog = await Task.Run(() => tiaService.CreateProject(projectDirectory, projectName, decision.CpuTypeIdentifier, decision.CpuName, decision.CpuIpAddress), cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                return Handled("未完成：新建项目或添加 PLC 失败。" + Environment.NewLine + ex.Message);
            }
            cancellationToken.ThrowIfCancellationRequested();

            string projectPath = ExtractSavedProjectPath(createLog);
            if (string.IsNullOrWhiteSpace(projectPath))
            {
                projectPath = Path.Combine(projectDirectory, projectName, projectName + ".ap17");
            }

            decision.ProjectPath = projectPath;
            if (string.IsNullOrWhiteSpace(decision.ProgramRequirement))
            {
                decision.ProgramRequirement = userText;
            }

            LocalToolResult programResult = await AddSclProgramAsync(decision, userText, client, cancellationToken).ConfigureAwait(false);
            LocalToolResult result = Handled("已完成：新建项目并写入程序。" + Environment.NewLine + programResult.Message);
            result.ProjectPath = projectPath;
            return result;
        }

        private async Task<LocalToolResult> AddSclProgramAsync(ToolCallDecision decision, string userText, DeepSeekClient client, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FixProgramArguments(decision, userText);

            if (string.IsNullOrWhiteSpace(decision.ProjectPath))
            {
                decision.ProjectPath = ResolveProjectFilePath(decision.ProjectDirectory);
            }

            if (string.IsNullOrWhiteSpace(decision.ProjectPath))
            {
                return Handled("需要博图项目文件路径或项目文件夹，例如 D:\\桌面\\cs\\ali 或 D:\\桌面\\cs\\ali\\ali.ap17。");
            }

            string projectPath = Path.GetFullPath(decision.ProjectPath);
            string outputFolder = string.IsNullOrWhiteSpace(settings.OutputFolder) ? Path.GetDirectoryName(projectPath) : settings.OutputFolder;
            List<PlcTagDefinition> tags = ExtractTags(userText);
            bool multiBlockRequest = LooksLikeMultiBlockRequest(userText);
            bool explicitBlockKind = HasExplicitBlockKind(userText);
            bool explicitBlockName = HasExplicitBlockName(userText);
            string blockKind = string.IsNullOrWhiteSpace(decision.BlockKind) ? "OB" : decision.BlockKind.Trim().ToUpperInvariant();
            if (multiBlockRequest)
            {
                blockKind = "AUTO";
            }
            else if (!explicitBlockKind)
            {
                blockKind = "OB";
            }

            string blockName = ResolveBlockName(decision, userText, blockKind, explicitBlockName);
            string requirement = BuildRequirementWithTags(string.IsNullOrWhiteSpace(decision.ProgramRequirement) ? userText : decision.ProgramRequirement, tags, blockKind);
            int maxAttempts = decision.MaxFixAttempts <= 0 ? 3 : Math.Min(decision.MaxFixAttempts, 5);

            string prompt = "Create a " + blockKind + " named \"" + blockName + "\". Requirement: " + requirement;
            string scl = TryBuildCompositeStartStopProgram(tags, userText);
            if (string.IsNullOrWhiteSpace(scl))
            {
                scl = TryBuildSimpleMainOb(tags, blockKind, blockName, userText);
            }
            if (string.IsNullOrWhiteSpace(scl))
            {
                scl = await client.CreateSclAsync(prompt, blockKind, cancellationToken).ConfigureAwait(false);
            }
            scl = NormalizeMainOb(scl);

            CompileAttemptResult compileResult = null;

            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (RequiresMainCaller(blockKind, multiBlockRequest) && !ContainsMainOb(scl))
                {
                    string missingMainLog = "生成的 SCL 不符合此工具要求：每个程序都必须包含 ORGANIZATION_BLOCK \"Main\" 作为 OB1 入口。可以创建 FB/FC/DB，但 Main 必须调用 FB/FC。不要创建其他 OB。";
                    if (attempt < maxAttempts)
                    {
                        scl = await client.FixSclAsync(requirement, blockKind, scl, missingMainLog, cancellationToken).ConfigureAwait(false);
                        scl = NormalizeMainOb(scl);
                        continue;
                    }

                    compileResult = new CompileAttemptResult { Success = false, Log = missingMainLog };
                    break;
                }

                string sourceName = blockName + "_try" + attempt;
                compileResult = await Task.Run(() => tiaService.AddSclSourceAndCompile(projectPath, outputFolder, sourceName, scl, tags), cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();

                if (compileResult.Success)
                {
                    LocalToolResult result = Handled(BuildProgramSummary(projectPath, compileResult.SourcePath, tags, scl, multiBlockRequest));
                    result.ProjectPath = projectPath;
                    return result;
                }

                if (attempt < maxAttempts)
                {
                    scl = await client.FixSclAsync(requirement, blockKind, scl, compileResult.Log, cancellationToken).ConfigureAwait(false);
                    scl = NormalizeMainOb(scl);
                }
            }

            return Handled("未完成：SCL 已生成，但自动修正后仍未编译通过。" + Environment.NewLine +
                "可以查看生成文件夹里的 SCL 文件，或把编译错误继续发给我修正。");
        }

        private LocalToolResult AddTagTable(ToolCallDecision decision)
        {
            string projectPath = decision.ProjectPath;
            if (string.IsNullOrWhiteSpace(projectPath))
            {
                return Handled("当前对话还没有绑定 TIA 项目，无法添加变量表。");
            }

            if (decision.Tags == null || decision.Tags.Count == 0)
            {
                return Handled("需要变量列表，例如 Start Bool %I0.0。");
            }

            string tableName = string.IsNullOrWhiteSpace(decision.TableName) ? "Auto_Tags" : decision.TableName;
            string log = tiaService.AddTagTable(projectPath, tableName, decision.Tags, true);
            LocalToolResult result = Handled("已完成：变量已写入变量表 `" + tableName + "`。" + Environment.NewLine +
                "变量数量：" + decision.Tags.Count);
            result.ProjectPath = projectPath;
            return result;
        }

        private static void ResolveProjectDirectoryAndName(ToolCallDecision decision, out string projectDirectory, out string projectName)
        {
            if (string.IsNullOrWhiteSpace(decision.ProjectDirectory) && string.IsNullOrWhiteSpace(decision.ProjectPath))
            {
                throw new InvalidOperationException("需要项目保存路径，例如 D:\\桌面\\cs。");
            }

            string directory = !string.IsNullOrWhiteSpace(decision.ProjectDirectory) ? decision.ProjectDirectory : decision.ProjectPath;
            string fullPath = Path.GetFullPath(directory);
            string trimmed = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            projectName = string.IsNullOrWhiteSpace(decision.ProjectName) ? Path.GetFileName(trimmed) : decision.ProjectName.Trim();
            projectDirectory = !string.IsNullOrWhiteSpace(decision.ProjectDirectory) ? trimmed : Path.GetDirectoryName(trimmed);

            if (string.IsNullOrWhiteSpace(projectDirectory))
            {
                projectDirectory = fullPath;
            }

            if (string.IsNullOrWhiteSpace(projectName))
            {
                projectName = "AutoPLC_Project";
            }
        }

        private static void FixCreateProjectArguments(ToolCallDecision decision, string userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
            {
                return;
            }

            string extractedProjectDirectory = null;
            string extractedProjectName = null;
            Match directoryMatch = Regex.Match(userText, @"(?:在|存在|保存到|放到)?([A-Za-z]:\\.*?)(?:的)?(?=路径下|目录下|文件夹下|下|里|中|，|,|。|；|;|\s|$)");
            if (directoryMatch.Success)
            {
                string path = CleanExtractedProjectPath(directoryMatch.Groups[1].Value);
                if (!Regex.IsMatch(path, @"\.ap\d+$", RegexOptions.IgnoreCase))
                {
                    extractedProjectDirectory = path;
                    decision.ProjectDirectory = extractedProjectDirectory;
                }
            }

            Match nameMatch = Regex.Match(userText, @"(?:项目名称为|项目名为|项目名称叫|项目名叫|名称为|名字为|名为|叫做|叫)\s*([A-Za-z0-9_\-一-鿿]+?)(?=(?:的)?(?:博图|TIA|V\d+|项目|工程|文件)|，|,|。|；|;|\s|$)", RegexOptions.IgnoreCase);
            if (nameMatch.Success)
            {
                extractedProjectName = CleanExtractedProjectName(nameMatch.Groups[1].Value);
                decision.ProjectName = extractedProjectName;
            }
            else
            {
                Match naturalNameMatch = Regex.Match(userText, @"新建(?:一个|个)?\s*([A-Za-z0-9_\-一-鿿]+?)\s*(?:博图)?(?:V\d+)?(?:项目|工程)", RegexOptions.IgnoreCase);
                if (naturalNameMatch.Success)
                {
                    extractedProjectName = CleanExtractedProjectName(naturalNameMatch.Groups[1].Value);
                    decision.ProjectName = extractedProjectName;
                }
            }

            FixPlcArguments(decision, userText);
            if (!string.IsNullOrWhiteSpace(extractedProjectDirectory))
            {
                decision.ProjectDirectory = extractedProjectDirectory;
            }
            if (!string.IsNullOrWhiteSpace(extractedProjectName))
            {
                decision.ProjectName = extractedProjectName;
            }
        }

        private static string CleanExtractedProjectPath(string value)
        {
            string path = (value ?? string.Empty).Trim();
            path = Regex.Replace(path, @"(?:的)?(?:路径下|目录下|文件夹下|下|里|中).*$", string.Empty);
            path = path.Trim().TrimEnd('的');
            return path;
        }

        private static string CleanExtractedProjectName(string value)
        {
            string name = (value ?? string.Empty).Trim();
            name = Regex.Replace(name, @"(?:的)?(?:博图|TIA|V\d+|项目|工程|文件).*$", string.Empty, RegexOptions.IgnoreCase);
            return name.Trim().TrimEnd('的');
        }

        private static void FixPlcArguments(ToolCallDecision decision, string userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
            {
                return;
            }

            Match projectMatch = Regex.Match(userText, ProjectFilePathPattern, RegexOptions.IgnoreCase);
            if (projectMatch.Success)
            {
                decision.ProjectPath = projectMatch.Value.Trim();
            }
            else
            {
                Match directoryMatch = Regex.Match(userText, @"(?:项目路径|项目文件夹|在)?(" + FolderPathPattern + @")(?=的项目|项目中|里|中|，|,|。|；|;|\s|$)");
                if (directoryMatch.Success)
                {
                    decision.ProjectDirectory = directoryMatch.Groups[1].Value.Trim();
                }
            }

            Match explicitTypeMatch = Regex.Match(userText, @"(?:CPU\s*类型标识|型号标识|TypeIdentifier)\s*[:：]\s*(OrderNumber\s*[:：]\s*[0-9A-Za-z]{4}\s*[0-9A-Za-z]{3}-[0-9A-Za-z]{5}-[0-9A-Za-z]{4}/V?\d+(?:\.\d+)*)", RegexOptions.IgnoreCase);
            if (explicitTypeMatch.Success)
            {
                decision.CpuTypeIdentifier = NormalizeOrderNumber(explicitTypeMatch.Groups[1].Value);
            }

            Match typeMatch = Regex.Match(userText, @"OrderNumber\s*[:：]\s*[0-9A-Za-z]{4}\s*[0-9A-Za-z]{3}-[0-9A-Za-z]{5}-[0-9A-Za-z]{4}/V?\d+(?:\.\d+)*", RegexOptions.IgnoreCase);
            if (typeMatch.Success)
            {
                decision.CpuTypeIdentifier = NormalizeOrderNumber(typeMatch.Value);
            }

            Match orderMatch = Regex.Match(userText, @"(?:订货号|Order\s*Number|OrderNumber)\s*[:：]?\s*([0-9A-Za-z]{4}\s*[0-9A-Za-z]{3}-[0-9A-Za-z]{5}-[0-9A-Za-z]{4})", RegexOptions.IgnoreCase);
            Match versionMatch = Regex.Match(userText, @"(?:版本|Version|Firmware|FW)\s*[:：]?\s*(V?\d+(?:\.\d+)*)", RegexOptions.IgnoreCase);

            if (orderMatch.Success)
            {
                string version = versionMatch.Success ? versionMatch.Groups[1].Value.Trim() : "V4.5";
                if (!version.StartsWith("V", StringComparison.OrdinalIgnoreCase))
                {
                    version = "V" + version;
                }
                decision.CpuTypeIdentifier = "OrderNumber:" + orderMatch.Groups[1].Value.Trim() + "/" + version;
            }

            string cpuName = ExtractPlcName(userText);
            if (!string.IsNullOrWhiteSpace(cpuName))
            {
                decision.CpuName = cpuName;
            }

            Match ipMatch = Regex.Match(userText, @"(?:IP\s*地址|IP|ip)\s*[:：]?\s*((?:\d{1,3}\.){3}\d{1,3})", RegexOptions.IgnoreCase);
            if (ipMatch.Success)
            {
                decision.CpuIpAddress = ipMatch.Groups[1].Value.Trim();
            }
        }

        private static string ExtractCpuTypeIdentifier(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            Match explicitTypeMatch = Regex.Match(text, @"(?:CPU\s*类型标识|型号标识|TypeIdentifier)\s*[:：]\s*(OrderNumber\s*[:：]\s*[0-9A-Za-z]{4}\s*[0-9A-Za-z]{3}-[0-9A-Za-z]{5}-[0-9A-Za-z]{4}/V?\d+(?:\.\d+)*)", RegexOptions.IgnoreCase);
            if (explicitTypeMatch.Success)
            {
                return NormalizeOrderNumber(explicitTypeMatch.Groups[1].Value);
            }

            Match typeMatch = Regex.Match(text, @"OrderNumber\s*[:：]\s*[0-9A-Za-z]{4}\s*[0-9A-Za-z]{3}-[0-9A-Za-z]{5}-[0-9A-Za-z]{4}/V?\d+(?:\.\d+)*", RegexOptions.IgnoreCase);
            if (typeMatch.Success)
            {
                return NormalizeOrderNumber(typeMatch.Value);
            }

            Match orderMatch = Regex.Match(text, @"(?:订货号|Order\s*Number|OrderNumber)\s*[:：]?\s*([0-9A-Za-z]{4}\s*[0-9A-Za-z]{3}-[0-9A-Za-z]{5}-[0-9A-Za-z]{4})", RegexOptions.IgnoreCase);
            Match versionMatch = Regex.Match(text, @"(?:版本|Version|Firmware|FW)\s*[:：]?\s*(V?\d+(?:\.\d+)*)", RegexOptions.IgnoreCase);
            if (orderMatch.Success)
            {
                string version = versionMatch.Success ? versionMatch.Groups[1].Value.Trim() : "V4.5";
                if (!version.StartsWith("V", StringComparison.OrdinalIgnoreCase))
                {
                    version = "V" + version;
                }
                return "OrderNumber:" + orderMatch.Groups[1].Value.Trim() + "/" + version;
            }

            return null;
        }

        private static string ExtractPlcName(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            Match labelMatch = Regex.Match(text, @"(?:PLC|CPU)\s*(?:名称|名字|名)\s*[:：]?\s*([A-Za-z0-9_\-一-鿿]+)", RegexOptions.IgnoreCase);
            if (labelMatch.Success)
            {
                return labelMatch.Groups[1].Value.Trim();
            }

            Match deviceNameMatch = Regex.Match(text, @"设备\s*(?:名称|名字|名)\s*[:：]?\s*([A-Za-z0-9_\-一-鿿]+)", RegexOptions.IgnoreCase);
            if (deviceNameMatch.Success)
            {
                return deviceNameMatch.Groups[1].Value.Trim();
            }

            Match naturalMatch = Regex.Match(text, @"(?:PLC|CPU|plc|cpu)\s*(?:叫|命名为|取名为)\s*([A-Za-z0-9_\-一-鿿]+)", RegexOptions.IgnoreCase);
            if (naturalMatch.Success)
            {
                return naturalMatch.Groups[1].Value.Trim();
            }

            return null;
        }

        private static string NormalizeOrderNumber(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return value;
            }

            string normalized = value.Trim().Replace('：', ':');
            normalized = Regex.Replace(normalized, @"\s+", " ");
            normalized = Regex.Replace(normalized, @"OrderNumber\s*:\s*", "OrderNumber:", RegexOptions.IgnoreCase);
            return normalized;
        }

        private static bool IsValidCpuTypeIdentifier(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            value = NormalizeOrderNumber(value);
            return Regex.IsMatch(value.Trim(), @"^OrderNumber:[0-9A-Za-z]{4}\s*[0-9A-Za-z]{3}-[0-9A-Za-z]{5}-[0-9A-Za-z]{4}/V?\d+(?:\.\d+)*$", RegexOptions.IgnoreCase);
        }

        private static LocalToolResult InvalidCpuTypeResult(string cpuTypeIdentifier)
        {
            return Handled("PLC 型号标识无效：" + cpuTypeIdentifier + Environment.NewLine +
                "请点击左侧“自动化”选择 CPU 型号后“一键复制”，或确认文本里包含 OrderNumber:订货号/版本。");
        }

        private static void FixProgramArguments(ToolCallDecision decision, string userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
            {
                return;
            }

            Match projectMatch = Regex.Match(userText, ProjectFilePathPattern, RegexOptions.IgnoreCase);
            if (projectMatch.Success)
            {
                decision.ProjectPath = projectMatch.Value.Trim();
            }
            else
            {
                Match directoryMatch = Regex.Match(userText, @"(?:路径下|这个路径下|在|项目在|项目路径是)?(" + FolderPathPattern + @")(?=的博图|这个项目|项目中|中帮我|里帮我|，|,|。|；|;|\s|$)");
                if (directoryMatch.Success)
                {
                    decision.ProjectDirectory = directoryMatch.Groups[1].Value.Trim();
                }
            }

            Match blockNameMatch = Regex.Match(userText, @"(?:块名为|程序块名为|程序名称为|名称为|名字为)([A-Za-z_][A-Za-z0-9_]*)");
            if (blockNameMatch.Success)
            {
                decision.BlockName = blockNameMatch.Groups[1].Value.Trim();
            }

            if (userText.IndexOf("FC", StringComparison.OrdinalIgnoreCase) >= 0 || ContainsAny(userText, "函数"))
            {
                decision.BlockKind = "FC";
            }
            else if (userText.IndexOf("OB", StringComparison.OrdinalIgnoreCase) >= 0 || ContainsAny(userText, "主程序"))
            {
                decision.BlockKind = "OB";
            }
            else if (userText.IndexOf("FB", StringComparison.OrdinalIgnoreCase) >= 0 || ContainsAny(userText, "功能块"))
            {
                decision.BlockKind = "FB";
            }
        }

        private static bool IsExistingProjectProgramRequest(string userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
            {
                return false;
            }

            bool hasProjectPath = Regex.IsMatch(userText, ProjectFilePathPattern, RegexOptions.IgnoreCase);
            bool hasFolderProjectPhrase = Regex.IsMatch(userText, FolderPathPattern + @"(?=的博图|这个项目|项目中|中帮我|里帮我)", RegexOptions.IgnoreCase);
            bool talksAboutExistingProject = ContainsAny(userText, "项目中", "这个项目", "的博图", "已有项目");

            return LooksLikeProgramRequest(userText) && (hasProjectPath || hasFolderProjectPhrase || talksAboutExistingProject);
        }

        private static bool LooksLikeProgramRequest(string userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
            {
                return false;
            }

            return ContainsAny(userText,
                "程序",
                "控制要求",
                "按钮",
                "指示灯",
                "点动",
                "启停",
                "写一段",
                "加进去");
        }

        private static bool LooksLikeNewProjectRequest(string userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
            {
                return false;
            }

            return Regex.IsMatch(userText, @"(?:新建|创建|建一个|建个)\s*(?!PLC\b|plc\b)[^\r\n，,。；;]*?(?:项目|工程|文件)", RegexOptions.IgnoreCase);
        }

        private static bool LooksLikePlcCreateRequest(string userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
            {
                return false;
            }

            return (ContainsAny(userText, "新建PLC", "新建 PLC", "添加PLC", "添加 PLC", "加PLC", "加 PLC", "新建plc", "添加plc")
                || userText.IndexOf("add plc", StringComparison.OrdinalIgnoreCase) >= 0
                || userText.IndexOf("create plc", StringComparison.OrdinalIgnoreCase) >= 0)
                && (userText.IndexOf("OrderNumber:", StringComparison.OrdinalIgnoreCase) >= 0
                    || userText.Contains("订货号")
                    || userText.IndexOf("CPU", StringComparison.OrdinalIgnoreCase) >= 0
                    || userText.IndexOf("PLC", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static bool HasCpuTypeIdentifier(string userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
            {
                return false;
            }

            return userText.IndexOf("OrderNumber:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                userText.Contains("订货号") ||
                Regex.IsMatch(userText, @"[0-9A-Za-z]{4}\s*[0-9A-Za-z]{3}-[0-9A-Za-z]{5}-[0-9A-Za-z]{4}/V?\d+(?:\.\d+)*", RegexOptions.IgnoreCase);
        }

        private static string BuildPlcSummarySuffix(ToolCallDecision decision)
        {
            var builder = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(decision.CpuName))
            {
                builder.AppendLine();
                builder.Append("PLC 名称：" + decision.CpuName);
            }

            if (!string.IsNullOrWhiteSpace(decision.CpuTypeIdentifier))
            {
                builder.AppendLine();
                builder.Append("PLC 型号：" + decision.CpuTypeIdentifier);
            }

            if (!string.IsNullOrWhiteSpace(decision.CpuIpAddress))
            {
                builder.AppendLine();
                builder.Append("PLC IP：" + decision.CpuIpAddress);
            }

            if (!string.IsNullOrWhiteSpace(decision.CpuTypeIdentifier))
            {
                builder.AppendLine();
                builder.Append("默认配置：不启用机密 PLC 组态数据保护，允许传统 PG/PC 通信，PLC 访问级别为完全访问权限。");
            }

            return builder.ToString();
        }

        private static bool LooksLikeMultiBlockRequest(string userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
            {
                return false;
            }

            return userText.IndexOf("FB", StringComparison.OrdinalIgnoreCase) >= 0
                || userText.IndexOf("FC", StringComparison.OrdinalIgnoreCase) >= 0
                || userText.IndexOf("DB", StringComparison.OrdinalIgnoreCase) >= 0
                || ContainsAny(userText, "新建一个FB", "新建一个FC", "新建一个DB", "新建一个 FB", "新建一个 FC", "新建一个 DB");
        }

        private static string GuessBlockName(string userText, string blockKind)
        {
            if (string.Equals(blockKind, "AUTO", StringComparison.OrdinalIgnoreCase))
            {
                return "AutoProgram";
            }

            if (string.Equals(blockKind, "OB", StringComparison.OrdinalIgnoreCase))
            {
                return "Main";
            }

            if (!string.IsNullOrWhiteSpace(userText) && ContainsAny(userText, "点动", "按钮", "指示灯"))
            {
                return blockKind + "_Jog";
            }

            if (!string.IsNullOrWhiteSpace(userText) && ContainsAny(userText, "启停"))
            {
                return blockKind + "_Motor";
            }

            return blockKind + "_Auto";
        }

        private static bool HasExplicitBlockKind(string userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
            {
                return false;
            }

            return userText.IndexOf("FB", StringComparison.OrdinalIgnoreCase) >= 0
                || userText.IndexOf("FC", StringComparison.OrdinalIgnoreCase) >= 0
                || userText.IndexOf("OB", StringComparison.OrdinalIgnoreCase) >= 0
                || ContainsAny(userText, "功能块", "函数", "主程序");
        }

        private static bool HasExplicitBlockName(string userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
            {
                return false;
            }

            return Regex.IsMatch(userText, @"(?:块名为|程序块名为|程序名称为|名称为|名字为)([A-Za-z_][A-Za-z0-9_]*)");
        }

        private static string ResolveBlockName(ToolCallDecision decision, string userText, string blockKind, bool explicitBlockName)
        {
            if (string.Equals(blockKind, "OB", StringComparison.OrdinalIgnoreCase) && !explicitBlockName)
            {
                return "Main";
            }

            if (!string.IsNullOrWhiteSpace(decision.BlockName))
            {
                return decision.BlockName.Trim();
            }

            return GuessBlockName(userText, blockKind);
        }

        private static List<PlcTagDefinition> ExtractTags(string userText)
        {
            var tags = new List<PlcTagDefinition>();
            if (string.IsNullOrWhiteSpace(userText))
            {
                return tags;
            }

            AddTagMatches(tags, userText, "启动按钮", "[IM]");
            AddTagMatches(tags, userText, "停止按钮", "[IM]");
            AddTagMatches(tags, userText, "按钮", "[IM]");
            AddTagMatches(tags, userText, "指示灯", "[QM]");
            AddFcStartStopFallbackTags(tags, userText);
            if (!HasAreaTag(tags, "Q"))
            {
                AddTagMatches(tags, userText, "灯", "[QM]");
            }
            AddTagMatches(tags, userText, "输出", "[QM]");
            AddTagMatches(tags, userText, "Start", "[IM]");
            AddTagMatches(tags, userText, "Stop", "[IM]");
            AddTagMatches(tags, userText, "Lamp", "[QM]");
            if (!LooksLikeDbDataOnlyRange(userText))
            {
                AddRangeTags(tags, userText);
            }
            return tags;
        }

        private static void AddTagMatches(List<PlcTagDefinition> tags, string userText, string tagName, string area)
        {
            string pattern = @"((?:新的)?" + Regex.Escape(tagName) + @").{0,12}?(?:地址(?:是|为)?|为|address(?:\s+is)?|=|：|:)?\s*%?(" + area + @"\d+\.\d+)";
            MatchCollection matches = Regex.Matches(userText, pattern, RegexOptions.IgnoreCase);
            foreach (Match match in matches)
            {
                string name = NormalizeTagName(match.Groups[1].Value);
                AddTag(tags, name, "Bool", "%" + match.Groups[2].Value.ToUpperInvariant());
            }
        }

        private static void AddFcStartStopFallbackTags(List<PlcTagDefinition> tags, string userText)
        {
            Match match = Regex.Match(userText, @"FC.{0,40}?%?([IM]\d+\.\d+).{0,6}?%?([IM]\d+\.\d+).{0,12}?%?([QM]\d+\.\d+)", RegexOptions.IgnoreCase);
            if (!match.Success)
            {
                return;
            }

            AddTag(tags, "FC启动按钮", "Bool", "%" + match.Groups[1].Value.ToUpperInvariant());
            AddTag(tags, "FC停止按钮", "Bool", "%" + match.Groups[2].Value.ToUpperInvariant());
            AddTag(tags, "FC指示灯", "Bool", "%" + match.Groups[3].Value.ToUpperInvariant());
        }

        private static void AddRangeTags(List<PlcTagDefinition> tags, string userText)
        {
            Match match = Regex.Match(userText, @"(?:地址分别为|分别为)\s*%?([IQM])(\d+)\.(\d+)\s*(?:-|~|到|至)\s*%?(?:[IQM])?(\d+)?\.(\d+)", RegexOptions.IgnoreCase);
            if (!match.Success)
            {
                return;
            }

            string area = match.Groups[1].Value.ToUpperInvariant();
            int byteStart = int.Parse(match.Groups[2].Value);
            int bitStart = int.Parse(match.Groups[3].Value);
            int byteEnd = match.Groups[4].Success ? int.Parse(match.Groups[4].Value) : byteStart;
            int bitEnd = int.Parse(match.Groups[5].Value);
            int index = 1;

            for (int currentByte = byteStart; currentByte <= byteEnd; currentByte++)
            {
                int startBit = currentByte == byteStart ? bitStart : 0;
                int endBit = currentByte == byteEnd ? bitEnd : 7;
                for (int bit = startBit; bit <= endBit; bit++)
                {
                    AddTag(tags, "指示灯" + index, "Bool", "%" + area + currentByte + "." + bit);
                    index++;
                }
            }
        }

        private static void AddTag(List<PlcTagDefinition> tags, string name, string dataTypeName, string logicalAddress)
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(logicalAddress) || ContainsAddress(tags, logicalAddress))
            {
                return;
            }

            string uniqueName = MakeUniqueTagName(tags, name);
            tags.Add(new PlcTagDefinition(uniqueName, dataTypeName, logicalAddress));
        }

        private static string NormalizeTagName(string name)
        {
            string value = (name ?? string.Empty).Trim();
            value = value.Replace("新的", "新");
            return value;
        }

        private static string MakeUniqueTagName(List<PlcTagDefinition> tags, string baseName)
        {
            if (!ContainsTag(tags, baseName))
            {
                return baseName;
            }

            int index = 2;
            while (ContainsTag(tags, baseName + index))
            {
                index++;
            }

            return baseName + index;
        }

        private static bool ContainsTag(List<PlcTagDefinition> tags, string name)
        {
            foreach (PlcTagDefinition tag in tags)
            {
                if (tag != null && string.Equals(tag.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsAddress(List<PlcTagDefinition> tags, string logicalAddress)
        {
            foreach (PlcTagDefinition tag in tags)
            {
                if (tag != null && string.Equals(tag.LogicalAddress, logicalAddress, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasAreaTag(List<PlcTagDefinition> tags, string area)
        {
            foreach (PlcTagDefinition tag in tags)
            {
                if (tag != null &&
                    !string.IsNullOrWhiteSpace(tag.LogicalAddress) &&
                    tag.LogicalAddress.StartsWith("%" + area, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static string BuildRequirementWithTags(string requirement, List<PlcTagDefinition> tags, string blockKind)
        {
            var builder = new StringBuilder();
            builder.AppendLine(requirement ?? string.Empty);
            if (tags != null && tags.Count > 0)
            {
                builder.AppendLine("请使用下面这些准确的 PLC 变量名和地址。在 SCL 中引用 PLC 变量时必须使用双引号变量名：");
                foreach (PlcTagDefinition tag in tags)
                {
                    builder.AppendLine("- \"" + tag.Name + "\" " + tag.DataTypeName + " " + tag.LogicalAddress);
                }
            }

            if (string.Equals(blockKind, "AUTO", StringComparison.OrdinalIgnoreCase))
            {
                builder.AppendLine("请为所有请求生成一个完整、可导入的 SCL 外部源。");
                builder.AppendLine("可以根据需求创建 FB、FC 和 DATA_BLOCK。");
                builder.AppendLine("运行入口必须始终是已有 OB1：源码中必须且只能包含一个 ORGANIZATION_BLOCK \"Main\"。");
                builder.AppendLine("Main 必须包含或调用所有可执行逻辑，包括 FB/FC 调用。");
                builder.AppendLine("除了 \"Main\" 之外，不要创建任何其他 ORGANIZATION_BLOCK。");
            }
            else if (string.Equals(blockKind, "FB", StringComparison.OrdinalIgnoreCase) || string.Equals(blockKind, "FC", StringComparison.OrdinalIgnoreCase))
            {
                builder.AppendLine("如果需要，请创建用户请求的 FB/FC，但运行入口必须始终是已有 OB1。");
                builder.AppendLine("源码中必须且只能包含一个名为 \"Main\" 的 ORGANIZATION_BLOCK。Main 必须调用请求的 FB/FC。");
                builder.AppendLine("不要创建其他 ORGANIZATION_BLOCK 名称，例如 \"FB_xxx\" 或 \"OB_xxx\"。");
            }
            else
            {
                builder.AppendLine("请生成或更新 ORGANIZATION_BLOCK \"Main\"，作为可运行的已有 OB1 程序。");
                builder.AppendLine("不要创建其他 ORGANIZATION_BLOCK 名称。");
            }

            return builder.ToString();
        }

        private static string TryBuildSimpleMainOb(List<PlcTagDefinition> tags, string blockKind, string blockName, string userText)
        {
            if (!string.Equals(blockKind, "OB", StringComparison.OrdinalIgnoreCase) || tags == null || tags.Count < 2)
            {
                return string.Empty;
            }

            string inputName = string.Empty;
            string outputName = string.Empty;
            foreach (PlcTagDefinition tag in tags)
            {
                if (tag == null || string.IsNullOrWhiteSpace(tag.LogicalAddress))
                {
                    continue;
                }

                if (tag.LogicalAddress.StartsWith("%I", StringComparison.OrdinalIgnoreCase) ||
                    tag.LogicalAddress.StartsWith("%M", StringComparison.OrdinalIgnoreCase))
                {
                    inputName = tag.Name;
                }
                else if (tag.LogicalAddress.StartsWith("%Q", StringComparison.OrdinalIgnoreCase))
                {
                    outputName = tag.Name;
                }
            }

            if (string.IsNullOrWhiteSpace(inputName) || string.IsNullOrWhiteSpace(outputName))
            {
                return string.Empty;
            }

            return "ORGANIZATION_BLOCK \"" + blockName + "\"" + Environment.NewLine +
                "TITLE = \"Main\"" + Environment.NewLine +
                "VERSION : 0.1" + Environment.NewLine +
                "BEGIN" + Environment.NewLine +
                "    \"" + outputName + "\" := \"" + inputName + "\";" + Environment.NewLine +
                "END_ORGANIZATION_BLOCK";
        }

        private static string TryBuildCompositeStartStopProgram(List<PlcTagDefinition> tags, string userText)
        {
            if (!LooksLikeCompositeStartStopRequest(userText))
            {
                return string.Empty;
            }

            string button = FindTagName(tags, "按钮", "按钮", "%I0.0", "%M10.0");
            string lamp = FindTagName(tags, "指示灯", "指示灯", "%Q0.0", "%M10.0");
            string fbStart = FindTagName(tags, "启动按钮", "启动按钮", "%I0.1", "%M10.1");
            string fbStop = FindTagName(tags, "停止按钮", "停止按钮", "%I0.2", "%M10.2");
            string fbLamp = FindTagName(tags, "新指示灯", "新指示灯", "%Q0.1", "%M10.1");
            string fcStart = FindTagName(tags, "FC启动按钮", "FC启动按钮", "%I0.3", "%M10.3");
            string fcStop = FindTagName(tags, "FC停止按钮", "FC停止按钮", "%I0.4", "%M10.4");
            string fcLamp = FindTagName(tags, "FC指示灯", "FC指示灯", "%Q0.3", "%M10.3");

            var builder = new StringBuilder();
            builder.AppendLine("FUNCTION_BLOCK \"FB_StartStop\"");
            builder.AppendLine("VERSION : 0.1");
            builder.AppendLine("VAR_INPUT");
            builder.AppendLine("    Start : Bool;");
            builder.AppendLine("    Stop : Bool;");
            builder.AppendLine("END_VAR");
            builder.AppendLine("VAR_OUTPUT");
            builder.AppendLine("    Lamp : Bool;");
            builder.AppendLine("END_VAR");
            builder.AppendLine("BEGIN");
            builder.AppendLine("    IF #Stop THEN");
            builder.AppendLine("        #Lamp := FALSE;");
            builder.AppendLine("    ELSIF #Start THEN");
            builder.AppendLine("        #Lamp := TRUE;");
            builder.AppendLine("    END_IF;");
            builder.AppendLine("END_FUNCTION_BLOCK");
            builder.AppendLine();
            builder.AppendLine("DATA_BLOCK \"DB_FB_StartStop\"");
            builder.AppendLine("VERSION : 0.1");
            builder.AppendLine("\"FB_StartStop\"");
            builder.AppendLine("BEGIN");
            builder.AppendLine("END_DATA_BLOCK");
            builder.AppendLine();
            builder.AppendLine("FUNCTION \"FC_StartStop\" : Void");
            builder.AppendLine("VERSION : 0.1");
            builder.AppendLine("VAR_INPUT");
            builder.AppendLine("    Start : Bool;");
            builder.AppendLine("    Stop : Bool;");
            builder.AppendLine("END_VAR");
            builder.AppendLine("VAR_IN_OUT");
            builder.AppendLine("    Lamp : Bool;");
            builder.AppendLine("END_VAR");
            builder.AppendLine("BEGIN");
            builder.AppendLine("    IF #Stop THEN");
            builder.AppendLine("        #Lamp := FALSE;");
            builder.AppendLine("    ELSIF #Start THEN");
            builder.AppendLine("        #Lamp := TRUE;");
            builder.AppendLine("    END_IF;");
            builder.AppendLine("END_FUNCTION");
            builder.AppendLine();
            builder.AppendLine("DATA_BLOCK \"DB_LightData\"");
            builder.AppendLine("VERSION : 0.1");
            builder.AppendLine("VAR");
            for (int i = 1; i <= 8; i++)
            {
                builder.AppendLine("    Light" + i + " : Bool;");
            }
            builder.AppendLine("END_VAR");
            builder.AppendLine("BEGIN");
            builder.AppendLine("END_DATA_BLOCK");
            builder.AppendLine();
            builder.AppendLine("ORGANIZATION_BLOCK \"Main\"");
            builder.AppendLine("TITLE = \"Main\"");
            builder.AppendLine("VERSION : 0.1");
            builder.AppendLine("BEGIN");
            builder.AppendLine("    \"" + lamp + "\" := \"" + button + "\";");
            builder.AppendLine("    \"DB_FB_StartStop\"(");
            builder.AppendLine("        Start := \"" + fbStart + "\",");
            builder.AppendLine("        Stop := \"" + fbStop + "\",");
            builder.AppendLine("        Lamp => \"" + fbLamp + "\");");
            builder.AppendLine("    \"FC_StartStop\"(");
            builder.AppendLine("        Start := \"" + fcStart + "\",");
            builder.AppendLine("        Stop := \"" + fcStop + "\",");
            builder.AppendLine("        Lamp := \"" + fcLamp + "\");");
            builder.AppendLine("END_ORGANIZATION_BLOCK");
            return builder.ToString();
        }

        private static bool LooksLikeCompositeStartStopRequest(string userText)
        {
            return !string.IsNullOrWhiteSpace(userText)
                && userText.IndexOf("FB", StringComparison.OrdinalIgnoreCase) >= 0
                && userText.IndexOf("FC", StringComparison.OrdinalIgnoreCase) >= 0
                && userText.IndexOf("DB", StringComparison.OrdinalIgnoreCase) >= 0
                && ContainsAny(userText, "起保停", "启动按钮", "停止按钮");
        }

        private static bool LooksLikeDbDataOnlyRange(string userText)
        {
            return !string.IsNullOrWhiteSpace(userText)
                && userText.IndexOf("DB", StringComparison.OrdinalIgnoreCase) >= 0
                && ContainsAny(userText, "里面写8个指示灯", "存8个指示灯", "存数据");
        }

        private static string FindTagNameByAddress(List<PlcTagDefinition> tags, string address, string fallbackName)
        {
            foreach (PlcTagDefinition tag in tags)
            {
                if (tag != null && string.Equals(tag.LogicalAddress, address, StringComparison.OrdinalIgnoreCase))
                {
                    return tag.Name;
                }
            }

            return fallbackName;
        }

        private static string FindTagName(List<PlcTagDefinition> tags, string preferredName, string fallbackName, params string[] addresses)
        {
            foreach (PlcTagDefinition tag in tags)
            {
                if (tag != null && string.Equals(tag.Name, preferredName, StringComparison.OrdinalIgnoreCase))
                {
                    return tag.Name;
                }
            }

            foreach (string address in addresses)
            {
                foreach (PlcTagDefinition tag in tags)
                {
                    if (tag != null && string.Equals(tag.LogicalAddress, address, StringComparison.OrdinalIgnoreCase))
                    {
                        return tag.Name;
                    }
                }
            }

            return fallbackName;
        }

        private static bool RequiresMainCaller(string blockKind, bool multiBlockRequest)
        {
            return multiBlockRequest
                || string.Equals(blockKind, "AUTO", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blockKind, "FB", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blockKind, "FC", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ContainsMainOb(string scl)
        {
            return !string.IsNullOrWhiteSpace(scl)
                && Regex.IsMatch(scl, @"ORGANIZATION_BLOCK\s+""Main""", RegexOptions.IgnoreCase);
        }

        private static string BuildProgramSummary(string projectPath, string sourcePath, List<PlcTagDefinition> tags, string scl, bool multiBlockRequest)
        {
            var builder = new StringBuilder();
            builder.AppendLine("已完成：程序已写入博图项目并编译通过。");
            builder.AppendLine("项目：" + projectPath);

            List<string> blocks = ExtractBlockNamesFromScl(scl);
            if (blocks.Count > 0)
            {
                builder.AppendLine("已生成/更新的块：" + string.Join("，", blocks.ToArray()));
            }
            else if (multiBlockRequest)
            {
                builder.AppendLine("已生成/更新多个程序块。");
            }
            else
            {
                builder.AppendLine("已更新：Main [OB1]");
            }

            if (tags != null && tags.Count > 0)
            {
                builder.AppendLine("变量表：Auto_Tags，新增/更新 " + tags.Count + " 个变量。");
            }

            if (!string.IsNullOrWhiteSpace(sourcePath))
            {
                builder.AppendLine("SCL 文件：" + sourcePath);
            }

            return builder.ToString().Trim();
        }

        private static List<string> ExtractBlockNamesFromScl(string scl)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(scl))
            {
                return result;
            }

            MatchCollection matches = Regex.Matches(scl, @"\b(ORGANIZATION_BLOCK|FUNCTION_BLOCK|FUNCTION|DATA_BLOCK)\s+""([^""]+)""", RegexOptions.IgnoreCase);
            foreach (Match match in matches)
            {
                string kind = match.Groups[1].Value.ToUpperInvariant();
                string name = match.Groups[2].Value;
                string label;
                if (kind == "ORGANIZATION_BLOCK")
                {
                    label = name + " [OB1]";
                }
                else if (kind == "FUNCTION_BLOCK")
                {
                    label = name + " [FB]";
                }
                else if (kind == "FUNCTION")
                {
                    label = name + " [FC]";
                }
                else
                {
                    label = name + " [DB]";
                }

                if (!result.Contains(label))
                {
                    result.Add(label);
                }
            }

            return result;
        }

        private static string NormalizeMainOb(string scl)
        {
            if (string.IsNullOrWhiteSpace(scl))
            {
                return string.Empty;
            }

            return Regex.Replace(scl, @"ORGANIZATION_BLOCK\s+""[^""]+""", "ORGANIZATION_BLOCK \"Main\"", RegexOptions.IgnoreCase);
        }

        private static string ExtractSavedProjectPath(string log)
        {
            if (string.IsNullOrWhiteSpace(log))
            {
                return string.Empty;
            }

            Match match = Regex.Match(log, @"Project saved:\s*(.+\.ap\d+)");
            return match.Success ? match.Groups[1].Value.Trim() : string.Empty;
        }

        private static string ResolveProjectFilePath(string projectDirectory)
        {
            if (string.IsNullOrWhiteSpace(projectDirectory))
            {
                return string.Empty;
            }

            string path = Path.GetFullPath(projectDirectory);
            if (File.Exists(path) && Regex.IsMatch(path, @"\.ap\d+$", RegexOptions.IgnoreCase))
            {
                return path;
            }

            if (!Directory.Exists(path))
            {
                return string.Empty;
            }

            string[] projects = Directory.GetFiles(path, "*.ap*", SearchOption.TopDirectoryOnly);
            if (projects.Length > 0)
            {
                return projects[0];
            }

            string folderName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            string guessed = Path.Combine(path, folderName + ".ap17");
            return File.Exists(guessed) ? guessed : string.Empty;
        }

        private static bool ContainsAny(string text, params string[] values)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            foreach (string value in values)
            {
                if (!string.IsNullOrEmpty(value) && text.Contains(value))
                {
                    return true;
                }
            }

            return false;
        }

        private static LocalToolResult Handled(string message)
        {
            return new LocalToolResult { Handled = true, Message = message };
        }
    }
}
