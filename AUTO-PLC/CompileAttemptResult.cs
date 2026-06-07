namespace AUTO_PLC
{
    internal sealed class CompileAttemptResult
    {
        public bool Success { get; set; }
        public string Log { get; set; }
        public string SourcePath { get; set; }
    }
}
