using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace AUTO_PLC
{
    internal sealed class PlcToolFunctions
    {
        private readonly AutoPlcSettings settings;
        private readonly TiaAutomationService tia;

        public PlcToolFunctions()
            : this(AutoPlcSettings.Load())
        {
        }

        public PlcToolFunctions(AutoPlcSettings settings)
        {
            this.settings = settings ?? new AutoPlcSettings();
            tia = new TiaAutomationService();
        }

        public void SaveSettings(AutoPlcSettings newSettings)
        {
            if (newSettings == null)
            {
                throw new ArgumentNullException("newSettings");
            }

            newSettings.Save();
        }

        public async Task<string> GenerateSclAsync(string userPrompt, string blockKind)
        {
            var client = new DeepSeekClient(settings.ApiKey, settings.BaseUrl, settings.Model);
            return await client.CreateSclAsync(userPrompt, blockKind).ConfigureAwait(false);
        }

        public async Task<string> AddFbFromPromptAsync(string userPrompt, string blockName)
        {
            string prompt = "Create a FUNCTION_BLOCK named \"" + blockName + "\". Requirement: " + userPrompt;
            string scl = await GenerateSclAsync(prompt, "FB").ConfigureAwait(false);
            return AddSclBlock(blockName, scl, true);
        }

        public async Task<string> AddFcFromPromptAsync(string userPrompt, string blockName)
        {
            string prompt = "Create a FUNCTION named \"" + blockName + "\". Requirement: " + userPrompt;
            string scl = await GenerateSclAsync(prompt, "FC").ConfigureAwait(false);
            return AddSclBlock(blockName, scl, true);
        }

        public async Task<string> AddMainObFromPromptAsync(string userPrompt)
        {
            string prompt = "Create an ORGANIZATION_BLOCK named \"Main\" for cyclic execution. Requirement: " + userPrompt;
            string scl = await GenerateSclAsync(prompt, "OB").ConfigureAwait(false);
            return AddSclBlock("Main_OB", scl, true);
        }

        public string CreateProject(string projectDirectory, string projectName, string cpuTypeIdentifier, string cpuName)
        {
            return tia.CreateProject(projectDirectory, projectName, cpuTypeIdentifier, cpuName);
        }

        public string AddPlcToProject(string projectPath, string cpuTypeIdentifier, string cpuName, string cpuIpAddress)
        {
            return tia.AddPlcToProject(projectPath, cpuTypeIdentifier, cpuName, cpuIpAddress);
        }

        public string AddSclBlock(string sourceName, string sclCode, bool compile)
        {
            return tia.AddSclSource(
                settings.ProjectPath,
                settings.OutputFolder,
                sourceName,
                sclCode,
                compile);
        }

        public string AddTagTable(string tableName, IEnumerable<PlcTagDefinition> tags, bool compile)
        {
            return tia.AddTagTable(settings.ProjectPath, tableName, tags, compile);
        }

        public string Compile()
        {
            return tia.CompileProject(settings.ProjectPath);
        }

    }
}
