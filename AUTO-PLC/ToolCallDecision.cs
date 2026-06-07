using System.Collections.Generic;

namespace AUTO_PLC
{
    internal sealed class ToolCallDecision
    {
        public string Action { get; set; }
        public string ToolName { get; set; }
        public string Reply { get; set; }
        public string ProjectDirectory { get; set; }
        public string ProjectPath { get; set; }
        public string ProjectName { get; set; }
        public string CpuTypeIdentifier { get; set; }
        public string CpuName { get; set; }
        public string CpuIpAddress { get; set; }
        public string TableName { get; set; }
        public string BlockName { get; set; }
        public string BlockKind { get; set; }
        public string ProgramRequirement { get; set; }
        public int MaxFixAttempts { get; set; }
        public List<PlcTagDefinition> Tags { get; set; }

        public ToolCallDecision()
        {
            Tags = new List<PlcTagDefinition>();
            MaxFixAttempts = 3;
        }
    }
}
