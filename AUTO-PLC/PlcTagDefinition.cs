namespace AUTO_PLC
{
    internal sealed class PlcTagDefinition
    {
        public string Name { get; set; }
        public string DataTypeName { get; set; }
        public string LogicalAddress { get; set; }

        public PlcTagDefinition()
        {
        }

        public PlcTagDefinition(string name, string dataTypeName, string logicalAddress)
        {
            Name = name;
            DataTypeName = dataTypeName;
            LogicalAddress = logicalAddress;
        }
    }
}
