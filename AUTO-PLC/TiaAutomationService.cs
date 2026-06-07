using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.ExternalSources;
using Siemens.Engineering.SW.Tags;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AUTO_PLC
{
    internal sealed class TiaAutomationService
    {
        private static readonly object PortalLock = new object();
        private static TiaPortal sharedPortal;
        private static Project sharedProject;
        private static string sharedProjectPath;
        private static bool sharedPortalWithUserInterface;
        private static bool sharedPortalAttached;

        private readonly bool startWithUserInterface;

        public TiaAutomationService()
            : this(true)
        {
        }

        public TiaAutomationService(bool startWithUserInterface)
        {
            this.startWithUserInterface = startWithUserInterface;
        }

        public static void ShutdownSharedPortal()
        {
            lock (PortalLock)
            {
                if (sharedProject != null && !sharedPortalAttached)
                {
                    try
                    {
                        sharedProject.Close();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                    catch (EngineeringTargetInvocationException)
                    {
                    }
                }
                sharedProject = null;
                sharedProjectPath = null;

                if (sharedPortal != null)
                {
                    sharedPortal.Dispose();
                    sharedPortal = null;
                    sharedPortalAttached = false;
                }
            }
        }

        public string CreateProject(string projectDirectory, string projectName, string cpuTypeIdentifier, string cpuName)
        {
            return CreateProject(projectDirectory, projectName, cpuTypeIdentifier, cpuName, null);
        }

        public string CreateProject(string projectDirectory, string projectName, string cpuTypeIdentifier, string cpuName, string cpuIpAddress)
        {
            if (string.IsNullOrWhiteSpace(projectDirectory))
            {
                throw new InvalidOperationException("Project directory is required.");
            }

            if (string.IsNullOrWhiteSpace(projectName))
            {
                throw new InvalidOperationException("Project name is required.");
            }

            var log = new StringBuilder();
            Directory.CreateDirectory(projectDirectory);

            lock (PortalLock)
            {
                TiaPortal tiaPortal = GetSharedPortal(startWithUserInterface);
                CloseSharedProject();
                string safeProjectName = MakeSafeName(projectName);
                string existingProjectPath = ResolveExistingProjectPath(projectDirectory, safeProjectName);
                bool projectExists = !string.IsNullOrWhiteSpace(existingProjectPath);
                Project project = projectExists
                    ? tiaPortal.Projects.Open(new FileInfo(existingProjectPath))
                    : tiaPortal.Projects.Create(new DirectoryInfo(projectDirectory), safeProjectName);
                sharedProject = project;
                sharedProjectPath = project.Path.FullName;

                log.AppendLine(projectExists ? "Project opened: " + project.Name : "Project created: " + project.Name);

                if (!string.IsNullOrWhiteSpace(cpuTypeIdentifier))
                {
                    cpuTypeIdentifier = NormalizeCpuTypeIdentifier(cpuTypeIdentifier);
                    if (!IsValidCpuTypeIdentifier(cpuTypeIdentifier))
                    {
                        log.AppendLine("CPU device skipped because cpuTypeIdentifier is invalid: " + cpuTypeIdentifier);
                    }
                    else
                    {
                        CreatePlcDevice(project, cpuTypeIdentifier, cpuName, cpuIpAddress, log);
                    }
                }
                else
                {
                    log.AppendLine("CPU device was not created because cpuTypeIdentifier is empty.");
                }

                project.Save();
                log.AppendLine("Project saved: " + project.Path.FullName);
            }

            return log.ToString();
        }

        public string AddPlcToProject(string projectPath, string cpuTypeIdentifier, string cpuName, string cpuIpAddress)
        {
            if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            {
                throw new FileNotFoundException("TIA Portal project file was not found.", projectPath);
            }

            if (string.IsNullOrWhiteSpace(cpuTypeIdentifier))
            {
                throw new InvalidOperationException("CPU type identifier is required.");
            }
            cpuTypeIdentifier = NormalizeCpuTypeIdentifier(cpuTypeIdentifier);
            if (!IsValidCpuTypeIdentifier(cpuTypeIdentifier))
            {
                throw new InvalidOperationException("PLC CPU 类型标识无效：" + cpuTypeIdentifier + Environment.NewLine +
                    "请使用左侧“自动化”选择 CPU 型号后“一键复制”，型号标识必须类似 OrderNumber:6ES7 215-1AG40-0XB0/V4.5。");
            }

            var log = new StringBuilder();

            lock (PortalLock)
            {
                Project project = GetSharedProject(projectPath);
                try
                {
                    CreatePlcDevice(project, cpuTypeIdentifier, cpuName, cpuIpAddress, log);
                    project.Save();
                    log.AppendLine("Project saved: " + project.Path.FullName);
                }
                catch (ObjectDisposedException)
                {
                    ResetSharedProjectReferences();
                    project = GetSharedProject(projectPath);
                    CreatePlcDevice(project, cpuTypeIdentifier, cpuName, cpuIpAddress, log);
                    project.Save();
                    log.AppendLine("Project reopened after stale TIA object and saved: " + project.Path.FullName);
                }
            }

            return log.ToString();
        }

        public string SaveSource(string outputFolder, string sourceName, string sclCode)
        {
            if (string.IsNullOrWhiteSpace(outputFolder))
            {
                throw new InvalidOperationException("SCL output folder is required.");
            }

            Directory.CreateDirectory(outputFolder);
            string safeName = MakeSafeName(sourceName);
            string path = Path.Combine(outputFolder, safeName + ".scl");
            File.WriteAllText(path, sclCode, Encoding.UTF8);
            return path;
        }

        private static string NormalizeCpuTypeIdentifier(string value)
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

            value = NormalizeCpuTypeIdentifier(value);
            return Regex.IsMatch(value.Trim(), @"^OrderNumber:[0-9A-Za-z]{4}\s*[0-9A-Za-z]{3}-[0-9A-Za-z]{5}-[0-9A-Za-z]{4}/V?\d+(?:\.\d+)*$", RegexOptions.IgnoreCase);
        }

        private static string BuildInvalidCpuTypeIdentifierMessage(string cpuTypeIdentifier, string cpuName)
        {
            return "PLC CPU 类型标识无效，已阻止调用博图添加设备。" + Environment.NewLine +
                "当前收到的类型标识：" + (string.IsNullOrWhiteSpace(cpuTypeIdentifier) ? "<空>" : cpuTypeIdentifier) + Environment.NewLine +
                "PLC 名称：" + (string.IsNullOrWhiteSpace(cpuName) ? "PLC_1" : cpuName) + Environment.NewLine +
                "请使用左侧“自动化”选择 CPU 型号后“一键复制”，类型标识必须类似 OrderNumber:6ES7 215-1AG40-0XB0/V4.5。";
        }

        private static string BuildHardwareNotFoundMessage(string cpuTypeIdentifier)
        {
            return "博图硬件目录中找不到这个 CPU 型号/固件版本组合：" + cpuTypeIdentifier + Environment.NewLine +
                "请在左侧“自动化”里换一个同订货号的版本，或选择较新的订货号（例如 -0XB0 后缀为 40 的型号通常支持更新固件）。";
        }

        private static string ResolveExistingProjectPath(string projectDirectory, string safeProjectName)
        {
            string directProject = Path.Combine(projectDirectory, safeProjectName + ".ap17");
            if (File.Exists(directProject))
            {
                return directProject;
            }

            string nestedProject = Path.Combine(projectDirectory, safeProjectName, safeProjectName + ".ap17");
            if (File.Exists(nestedProject))
            {
                return nestedProject;
            }

            return null;
        }

        private static void CreatePlcDevice(Project project, string cpuTypeIdentifier, string cpuName, string cpuIpAddress, StringBuilder log)
        {
            cpuTypeIdentifier = NormalizeCpuTypeIdentifier(cpuTypeIdentifier);
            if (!IsValidCpuTypeIdentifier(cpuTypeIdentifier))
            {
                throw new InvalidOperationException(BuildInvalidCpuTypeIdentifierMessage(cpuTypeIdentifier, cpuName));
            }

            string deviceName = string.IsNullOrWhiteSpace(cpuName) ? "PLC_1" : cpuName;
            string safeDeviceName = MakeSafeName(deviceName);
            string actualTypeIdentifier;
            Device device = CreateDeviceWithVersionFallback(project, cpuTypeIdentifier, safeDeviceName, cpuName, out actualTypeIdentifier);
            if (!string.Equals(actualTypeIdentifier, cpuTypeIdentifier, StringComparison.OrdinalIgnoreCase))
            {
                log.AppendLine("CPU type identifier fallback: " + cpuTypeIdentifier + " -> " + actualTypeIdentifier);
            }
            log.AppendLine("CPU device created: " + safeDeviceName + " (" + actualTypeIdentifier + ")");
            ApplyDefaultPlcSettings(device, cpuIpAddress, log);
        }

        private static Device CreateDeviceWithVersionFallback(Project project, string cpuTypeIdentifier, string safeDeviceName, string cpuName, out string actualTypeIdentifier)
        {
            EngineeringTargetInvocationException lastHardwareNotFound = null;
            foreach (string candidate in BuildCpuTypeIdentifierCandidates(cpuTypeIdentifier))
            {
                try
                {
                    actualTypeIdentifier = candidate;
                    return project.Devices.CreateWithItem(candidate, safeDeviceName, safeDeviceName);
                }
                catch (EngineeringTargetInvocationException ex)
                {
                    if (IsUnknownTypeIdentifier(ex))
                    {
                        throw new InvalidOperationException(BuildInvalidCpuTypeIdentifierMessage(candidate, cpuName), ex);
                    }

                    if (IsHardwareTypeNotFound(ex))
                    {
                        lastHardwareNotFound = ex;
                        continue;
                    }

                    throw;
                }
            }

            actualTypeIdentifier = cpuTypeIdentifier;
            throw new InvalidOperationException(BuildHardwareNotFoundMessage(cpuTypeIdentifier), lastHardwareNotFound);
        }

        private static IEnumerable<string> BuildCpuTypeIdentifierCandidates(string cpuTypeIdentifier)
        {
            yield return cpuTypeIdentifier;

            Match match = Regex.Match(cpuTypeIdentifier, @"^(OrderNumber:[^/]+)/V?\d+(?:\.\d+)*$", RegexOptions.IgnoreCase);
            if (!match.Success)
            {
                yield break;
            }

            string orderNumberPart = match.Groups[1].Value;
            string[] versions = new[] { "V4.5", "V4.4", "V4.3", "V4.2", "V4.1", "V4.0", "V3.0", "V2.2", "V2.1", "V2.0" };
            foreach (string version in versions)
            {
                string candidate = orderNumberPart + "/" + version;
                if (!string.Equals(candidate, cpuTypeIdentifier, StringComparison.OrdinalIgnoreCase))
                {
                    yield return candidate;
                }
            }
        }

        private static bool IsUnknownTypeIdentifier(EngineeringTargetInvocationException ex)
        {
            return ex != null &&
                ex.Message != null &&
                ex.Message.IndexOf("Unknown TypeIdentifier", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsHardwareTypeNotFound(EngineeringTargetInvocationException ex)
        {
            return ex != null &&
                ex.Message != null &&
                ex.Message.IndexOf("No hardware object found", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void ApplyDefaultPlcSettings(Device device, string cpuIpAddress, StringBuilder log)
        {
            if (device == null)
            {
                return;
            }

            foreach (DeviceItem item in device.DeviceItems)
            {
                ApplyDefaultPlcSettings(item, cpuIpAddress, log);
            }
        }

        private static void ApplyDefaultPlcSettings(DeviceItem item, string cpuIpAddress, StringBuilder log)
        {
            if (item == null)
            {
                return;
            }

            ApplyPlcProtectionSettings(item, log);
            TrySetAttribute(item, "ProtectionOfConfidentialPLCConfigurationData", false, log);
            TrySetAttribute(item, "ProtectConfidentialPLCConfigurationData", false, log);
            TrySetAttribute(item, "OnlySecureCommunication", false, log);
            TrySetAttribute(item, "PermitOnlySecureCommunication", false, log);
            TrySetAttribute(item, "AccessLevel", "FullAccess", log);

            if (!string.IsNullOrWhiteSpace(cpuIpAddress))
            {
                NetworkInterface networkInterface = item.GetService<NetworkInterface>();
                if (networkInterface != null)
                {
                    foreach (Node node in networkInterface.Nodes)
                    {
                        TrySetAttribute(node, "Address", cpuIpAddress, log);
                        TrySetAttribute(node, "IpAddress", cpuIpAddress, log);
                        TrySetAttribute(node, "IPAddress", cpuIpAddress, log);
                    }
                }
            }

            foreach (DeviceItem child in item.DeviceItems)
            {
                ApplyDefaultPlcSettings(child, cpuIpAddress, log);
            }
        }

        private static void ApplyPlcProtectionSettings(DeviceItem item, StringBuilder log)
        {
            PlcMasterSecretConfigurator masterSecret = item.GetService<PlcMasterSecretConfigurator>();
            if (masterSecret != null)
            {
                MasterSecretConfiguration configuration;
                try
                {
                    configuration = masterSecret.MasterSecretConfiguration;
                }
                catch (Exception readEx)
                {
                    if (log != null)
                    {
                        log.AppendLine("PLC master secret status was not read: " + readEx.Message);
                    }

                    configuration = MasterSecretConfiguration.None;
                }

                if (configuration == MasterSecretConfiguration.None)
                {
                    if (log != null)
                    {
                        log.AppendLine("PLC master secret protection is disabled.");
                    }
                }
                else
                {
                    try
                    {
                        masterSecret.Unprotect();
                        if (log != null)
                        {
                            log.AppendLine("PLC master secret protection unprotected.");
                        }
                    }
                    catch (Exception unprotectEx)
                    {
                        if (log != null)
                        {
                            log.AppendLine("PLC master secret protection was not unprotected: " + unprotectEx.Message);
                        }

                        try
                        {
                            masterSecret.Reset();
                            if (log != null)
                            {
                                log.AppendLine("PLC master secret protection reset.");
                            }
                        }
                        catch (Exception resetEx)
                        {
                            if (log != null)
                            {
                                log.AppendLine("PLC master secret protection was not reset: " + resetEx.Message);
                            }
                        }
                    }
                }
            }

            PlcAccessLevelProvider accessLevelProvider = item.GetService<PlcAccessLevelProvider>();
            if (accessLevelProvider != null)
            {
                try
                {
                    accessLevelProvider.PlcProtectionAccessLevel = PlcProtectionAccessLevel.FullAccess;
                    if (log != null)
                    {
                        log.AppendLine("PLC access level set: FullAccess.");
                    }
                }
                catch (Exception ex)
                {
                    if (log != null)
                    {
                        log.AppendLine("PLC access level not set: " + ex.Message);
                    }
                }
            }
        }

        private static void TrySetAttribute(IEngineeringObject engineeringObject, string name, object value, StringBuilder log)
        {
            if (engineeringObject == null || string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            try
            {
                engineeringObject.SetAttribute(name, value);
                if (log != null)
                {
                    log.AppendLine("Attribute set: " + name + " = " + value);
                }
            }
            catch
            {
                if (log != null)
                {
                    log.AppendLine("Attribute not set: " + name);
                }
            }
        }

        public string AddSclSource(string projectPath, string outputFolder, string sourceName, string sclCode, bool compile)
        {
            string sclPath = SaveSource(outputFolder, sourceName, sclCode);
            return ImportSource(projectPath, sclPath, sourceName, compile);
        }

        public CompileAttemptResult AddSclSourceAndCompile(string projectPath, string outputFolder, string sourceName, string sclCode)
        {
            return AddSclSourceAndCompileInternal(projectPath, outputFolder, sourceName, sclCode, null);
        }

        public CompileAttemptResult AddSclSourceAndCompile(string projectPath, string outputFolder, string sourceName, string sclCode, IEnumerable<PlcTagDefinition> tags)
        {
            return AddSclSourceAndCompileInternal(projectPath, outputFolder, sourceName, sclCode, tags);
        }

        private CompileAttemptResult AddSclSourceAndCompileInternal(string projectPath, string outputFolder, string sourceName, string sclCode, IEnumerable<PlcTagDefinition> tags)
        {
            var result = new CompileAttemptResult();
            try
            {
                string sclPath = SaveSource(outputFolder, sourceName, sclCode);
                result.SourcePath = sclPath;
                result.Log = ImportSource(projectPath, sclPath, sourceName, true, tags);
                result.Success = IsCompileSuccess(result.Log);
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Log = ex.ToString();
            }

            return result;
        }

        public string ImportSource(string projectPath, string sclPath, string sourceName, bool compile)
        {
            return ImportSource(projectPath, sclPath, sourceName, compile, null);
        }

        public string ImportSource(string projectPath, string sclPath, string sourceName, bool compile, IEnumerable<PlcTagDefinition> tags)
        {
            if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            {
                throw new FileNotFoundException("TIA Portal project file was not found.", projectPath);
            }

            if (string.IsNullOrWhiteSpace(sclPath) || !File.Exists(sclPath))
            {
                throw new FileNotFoundException("SCL source file was not found.", sclPath);
            }

            var log = new StringBuilder();

            lock (PortalLock)
            {
                Project project = GetSharedProject(projectPath);
                log.AppendLine("Project opened: " + project.Name);
                PlcSoftware plc = GetRequiredPlcSoftware(project);

                AddTags(plc, "Auto_Tags", tags, log);
                DeleteBlocksBeforeImport(plc, sclPath, log);

                PlcExternalSource source = plc.ExternalSourceGroup.ExternalSources.CreateFromFile(MakeSafeName(sourceName), sclPath);
                log.AppendLine("External source added: " + source.Name);

                source.GenerateBlocksFromSource(GenerateBlockOption.KeepOnError);
                log.AppendLine("Blocks generated from source.");

                if (compile)
                {
                    CompilePlc(plc, log);
                }

                project.Save();
                log.AppendLine("Project saved.");
            }

            return log.ToString();
        }

        public string ImportAndCompile(string projectPath, string sclPath, string sourceName)
        {
            return ImportSource(projectPath, sclPath, sourceName, true);
        }

        public string AddTagTable(string projectPath, string tableName, IEnumerable<PlcTagDefinition> tags, bool compile)
        {
            if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            {
                throw new FileNotFoundException("TIA Portal project file was not found.", projectPath);
            }

            var log = new StringBuilder();

            lock (PortalLock)
            {
                Project project = GetSharedProject(projectPath);
                PlcSoftware plc = GetRequiredPlcSoftware(project);
                AddTags(plc, tableName, tags, log);

                if (compile)
                {
                    CompilePlc(plc, log);
                }

                project.Save();
                log.AppendLine("Project saved.");
            }

            return log.ToString();
        }

        public string CompileProject(string projectPath)
        {
            var log = new StringBuilder();

            lock (PortalLock)
            {
                Project project = GetSharedProject(projectPath);
                PlcSoftware plc = GetRequiredPlcSoftware(project);
                CompilePlc(plc, log);
            }

            return log.ToString();
        }

        private static TiaPortal GetSharedPortal(bool withUserInterface)
        {
            if (sharedPortal != null && (sharedPortalWithUserInterface == withUserInterface || sharedPortalAttached))
            {
                return sharedPortal;
            }

            TiaPortal attachedPortal = AttachToAnyOpenPortal();
            if (attachedPortal != null)
            {
                return attachedPortal;
            }

            if (sharedPortal != null)
            {
                CloseSharedProject();
                sharedPortal.Dispose();
                sharedPortal = null;
                sharedPortalAttached = false;
            }

            TiaPortalMode mode = withUserInterface ? TiaPortalMode.WithUserInterface : TiaPortalMode.WithoutUserInterface;
            sharedPortal = new TiaPortal(mode);
            sharedPortalWithUserInterface = withUserInterface;
            sharedPortalAttached = false;
            return sharedPortal;
        }

        private Project GetSharedProject(string projectPath)
        {
            return GetSharedProject(projectPath, false);
        }

        private Project GetSharedProject(string projectPath, bool preferOpenPortal)
        {
            string fullPath = Path.GetFullPath(projectPath);

            if (sharedProject != null &&
                string.Equals(sharedProjectPath, fullPath, StringComparison.OrdinalIgnoreCase))
            {
                if (!IsProjectUsable(sharedProject, fullPath))
                {
                    ResetSharedProjectReferences();
                }
                else
                {
                if (preferOpenPortal && !sharedPortalAttached)
                {
                    TiaPortal attachedPortal = AttachToOpenProjectPortal(fullPath);
                    if (attachedPortal != null)
                    {
                        sharedProject = FindOpenProject(attachedPortal, fullPath);
                        if (sharedProject == null)
                        {
                            sharedProject = attachedPortal.Projects.Open(new FileInfo(fullPath));
                        }
                        sharedProjectPath = fullPath;
                        return sharedProject;
                    }
                }

                return sharedProject;
                }
            }

            TiaPortal tiaPortal = AttachToOpenProjectPortal(fullPath);
            if (tiaPortal == null)
            {
                tiaPortal = GetSharedPortal(startWithUserInterface);
            }

            CloseSharedProject();
            sharedProject = FindOpenProject(tiaPortal, fullPath);
            if (sharedProject == null)
            {
                sharedProject = tiaPortal.Projects.Open(new FileInfo(fullPath));
            }
            sharedProjectPath = fullPath;
            return sharedProject;
        }

        private static bool IsProjectUsable(Project project, string projectPath)
        {
            if (project == null)
            {
                return false;
            }

            try
            {
                return project.Path != null &&
                    string.Equals(Path.GetFullPath(project.Path.FullName), projectPath, StringComparison.OrdinalIgnoreCase);
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
            catch
            {
                return false;
            }
        }

        private static void ResetSharedProjectReferences()
        {
            sharedProject = null;
            sharedProjectPath = null;

            if (sharedPortal != null && !sharedPortalAttached)
            {
                try
                {
                    sharedPortal.Dispose();
                }
                catch
                {
                }

                sharedPortal = null;
            }
        }

        private static void CloseSharedProject()
        {
            if (sharedProject != null)
            {
                if (!sharedPortalAttached)
                {
                    try
                    {
                        sharedProject.Close();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                    catch (EngineeringTargetInvocationException)
                    {
                    }
                }
                sharedProject = null;
                sharedProjectPath = null;
            }
        }

        private static TiaPortal AttachToOpenProjectPortal(string projectPath)
        {
            try
            {
                foreach (TiaPortalProcess process in TiaPortal.GetProcesses())
                {
                    string openProjectPath = process.ProjectPath == null ? string.Empty : process.ProjectPath.FullName;
                    if (string.IsNullOrWhiteSpace(openProjectPath))
                    {
                        continue;
                    }

                    string fullOpenProjectPath = Path.GetFullPath(openProjectPath);
                    if (!string.Equals(fullOpenProjectPath, projectPath, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (sharedPortal != null)
                    {
                        CloseSharedProject();
                        sharedPortal.Dispose();
                    }

                    sharedPortal = process.Attach();
                    sharedPortalWithUserInterface = process.Mode == TiaPortalMode.WithUserInterface;
                    sharedPortalAttached = true;
                    return sharedPortal;
                }
            }
            catch
            {
            }

            return null;
        }

        private static TiaPortal AttachToAnyOpenPortal()
        {
            try
            {
                foreach (TiaPortalProcess process in TiaPortal.GetProcesses())
                {
                    if (sharedPortal != null)
                    {
                        CloseSharedProject();
                        if (!sharedPortalAttached)
                        {
                            sharedPortal.Dispose();
                        }
                    }

                    sharedPortal = process.Attach();
                    sharedPortalWithUserInterface = process.Mode == TiaPortalMode.WithUserInterface;
                    sharedPortalAttached = true;
                    return sharedPortal;
                }
            }
            catch
            {
            }

            return null;
        }

        private static Project FindOpenProject(TiaPortal tiaPortal, string projectPath)
        {
            foreach (Project project in tiaPortal.Projects)
            {
                if (project != null &&
                    project.Path != null &&
                    string.Equals(Path.GetFullPath(project.Path.FullName), projectPath, StringComparison.OrdinalIgnoreCase))
                {
                    return project;
                }
            }

            return null;
        }

        private static void CompilePlc(PlcSoftware plc, StringBuilder log)
        {
            var compilable = plc.GetService<ICompilable>();
            if (compilable == null)
            {
                throw new InvalidOperationException("The current PLC does not support compile service.");
            }

            CompilerResult compileResult = compilable.Compile();
            log.AppendLine("Compile state: " + compileResult.State);
            log.AppendLine("Errors: " + compileResult.ErrorCount + ", warnings: " + compileResult.WarningCount);

            foreach (CompilerResultMessage message in compileResult.Messages)
            {
                log.AppendLine(message.DateTime + " | " + message.State + " | " + message.Description);
            }
        }

        private static void AddTags(PlcSoftware plc, string tableName, IEnumerable<PlcTagDefinition> tags, StringBuilder log)
        {
            if (tags == null)
            {
                return;
            }

            PlcTagTable table = plc.TagTableGroup.TagTables.Find(tableName);
            if (table == null)
            {
                table = plc.TagTableGroup.TagTables.Create(tableName);
                log.AppendLine("Tag table created: " + tableName);
            }
            else
            {
                log.AppendLine("Tag table exists: " + tableName);
            }

            foreach (PlcTagDefinition tag in tags)
            {
                if (tag == null || string.IsNullOrWhiteSpace(tag.Name))
                {
                    continue;
                }

                PlcTag existing = table.Tags.Find(tag.Name);
                if (existing == null)
                {
                    table.Tags.Create(tag.Name, tag.DataTypeName, tag.LogicalAddress);
                    log.AppendLine("Tag created: " + tag.Name + " " + tag.DataTypeName + " " + tag.LogicalAddress);
                }
                else if (!string.Equals(existing.LogicalAddress, tag.LogicalAddress, StringComparison.OrdinalIgnoreCase))
                {
                    string uniqueName = MakeUniqueTagName(table, tag.Name);
                    table.Tags.Create(uniqueName, tag.DataTypeName, tag.LogicalAddress);
                    log.AppendLine("Tag created: " + uniqueName + " " + tag.DataTypeName + " " + tag.LogicalAddress);
                }
                else
                {
                    existing.DataTypeName = tag.DataTypeName;
                    existing.LogicalAddress = tag.LogicalAddress;
                    log.AppendLine("Tag updated: " + tag.Name + " " + tag.DataTypeName + " " + tag.LogicalAddress);
                }
            }
        }

        private static string MakeUniqueTagName(PlcTagTable table, string baseName)
        {
            int index = 1;
            string candidate = baseName + index;
            while (table.Tags.Find(candidate) != null)
            {
                index++;
                candidate = baseName + index;
            }

            return candidate;
        }

        private static void DeleteBlocksBeforeImport(PlcSoftware plc, string sclPath, StringBuilder log)
        {
            foreach (string blockName in ExtractBlockNames(sclPath))
            {
                if (string.Equals(blockName, "Main", StringComparison.OrdinalIgnoreCase))
                {
                    log.AppendLine("Existing Main [OB1] is kept and will be updated by source generation.");
                    continue;
                }

                PlcBlock existing = plc.BlockGroup.Blocks.Find(blockName);
                if (existing != null)
                {
                    existing.Delete();
                    log.AppendLine("Existing block deleted before import: " + blockName);
                }
            }
        }

        private static IEnumerable<string> ExtractBlockNames(string sclPath)
        {
            string text = File.ReadAllText(sclPath, Encoding.UTF8);
            string[] markers = new[] { "ORGANIZATION_BLOCK", "FUNCTION_BLOCK", "FUNCTION" };

            foreach (string marker in markers)
            {
                int index = 0;
                while (index >= 0 && index < text.Length)
                {
                    index = text.IndexOf(marker, index, StringComparison.OrdinalIgnoreCase);
                    if (index < 0)
                    {
                        break;
                    }

                    int quoteStart = text.IndexOf('"', index + marker.Length);
                    if (quoteStart < 0)
                    {
                        break;
                    }

                    int quoteEnd = text.IndexOf('"', quoteStart + 1);
                    if (quoteEnd < 0)
                    {
                        break;
                    }

                    string name = text.Substring(quoteStart + 1, quoteEnd - quoteStart - 1).Trim();
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        yield return name;
                    }

                    index = quoteEnd + 1;
                }
            }
        }

        private static bool IsCompileSuccess(string log)
        {
            if (string.IsNullOrWhiteSpace(log))
            {
                return false;
            }

            return log.IndexOf("Errors: 0", StringComparison.OrdinalIgnoreCase) >= 0
                && log.IndexOf("Compile state: Error", StringComparison.OrdinalIgnoreCase) < 0;
        }

        private static PlcSoftware GetRequiredPlcSoftware(Project project)
        {
            PlcSoftware plc = FindPlcSoftware(project);
            if (plc == null)
            {
                throw new InvalidOperationException("No PLC Software was found in the project.");
            }

            return plc;
        }

        private static PlcSoftware FindPlcSoftware(Project project)
        {
            foreach (Device device in project.Devices)
            {
                PlcSoftware software = FindPlcSoftware(device.DeviceItems);
                if (software != null)
                {
                    return software;
                }
            }

            return null;
        }

        private static PlcSoftware FindPlcSoftware(DeviceItemComposition items)
        {
            foreach (DeviceItem item in items)
            {
                SoftwareContainer softwareContainer = item.GetService<SoftwareContainer>();
                if (softwareContainer != null)
                {
                    var plc = softwareContainer.Software as PlcSoftware;
                    if (plc != null)
                    {
                        return plc;
                    }
                }

                PlcSoftware child = FindPlcSoftware(item.DeviceItems);
                if (child != null)
                {
                    return child;
                }
            }

            return null;
        }

        private static string MakeSafeName(string value)
        {
            string name = string.IsNullOrWhiteSpace(value)
                ? "AutoPLC_" + DateTime.Now.ToString("yyyyMMdd_HHmmss")
                : value.Trim();

            foreach (char invalid in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(invalid, '_');
            }

            return name;
        }
    }
}
