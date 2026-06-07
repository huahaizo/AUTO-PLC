using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AUTO_PLC
{
    internal sealed class DeepSeekClient
    {
        private readonly string apiKey;
        private readonly string baseUrl;
        private readonly string model;
        private readonly JavaScriptSerializer serializer = new JavaScriptSerializer();

        public DeepSeekClient(string apiKey, string baseUrl, string model)
        {
            this.apiKey = apiKey;
            this.baseUrl = string.IsNullOrWhiteSpace(baseUrl) ? "https://api.deepseek.com" : baseUrl.TrimEnd('/');
            this.model = string.IsNullOrWhiteSpace(model) ? "deepseek-v4-pro" : model.Trim();
        }

        public Task<string> ChatAsync(string userPrompt)
        {
            return SendChatAsync("你是 AUTO-PLC 的自动化与 PLC 编程助手。请使用用户的语言回答，默认使用中文。", userPrompt, 0.4);
        }

        public async Task<string> ChatAsync(IEnumerable<ChatMessage> history)
        {
            return await SendHistoryAsync("你是 AUTO-PLC 的自动化与 PLC 编程助手。除非用户明确要求其他语言，否则默认使用中文回答。", history, 0.4).ConfigureAwait(false);
        }

        public async Task<string> ChatAsync(IEnumerable<ChatMessage> history, CancellationToken cancellationToken)
        {
            return await SendHistoryAsync("你是 AUTO-PLC 的自动化与 PLC 编程助手。除非用户明确要求其他语言，否则默认使用中文回答。", history, 0.4, cancellationToken).ConfigureAwait(false);
        }

        public async Task<ToolCallDecision> DecideToolAsync(IEnumerable<ChatMessage> history)
        {
            return await DecideToolAsync(history, CancellationToken.None).ConfigureAwait(false);
        }

        public async Task<ToolCallDecision> DecideToolAsync(IEnumerable<ChatMessage> history, CancellationToken cancellationToken)
        {
            string systemPrompt =
                "你是 AUTO-PLC 的本地工具调度器。请判断用户最新消息是否需要调用本地工具。" + Environment.NewLine +
                "只能输出 JSON，不要输出 Markdown，不要解释。" + Environment.NewLine +
                "可用工具：" + Environment.NewLine +
                "1. create_tia_project：新建 TIA Portal 项目。字段：ProjectDirectory、ProjectName，可选 CpuTypeIdentifier、CpuName、CpuIpAddress。" + Environment.NewLine +
                "2. add_tag_table：添加 PLC 变量表。字段：TableName、Tags。Tags 每一项使用 Name、DataTypeName、LogicalAddress。" + Environment.NewLine +
                "3. add_scl_program：向已有 TIA 项目添加一个或多个 SCL 程序块并编译。一次调用可以创建/更新 Main OB1、FB、FC、DB。字段：ProjectPath、ProjectDirectory、BlockName、BlockKind、ProgramRequirement、MaxFixAttempts。" + Environment.NewLine +
                "4. create_project_and_add_scl_program：新建 TIA 项目，然后添加 SCL 程序并编译。字段：ProjectDirectory、ProjectName、BlockName、BlockKind、ProgramRequirement、MaxFixAttempts。" + Environment.NewLine +
                "5. add_plc_to_project：向已有 TIA 项目添加 PLC 设备。字段：ProjectPath、ProjectDirectory、CpuTypeIdentifier、CpuName、CpuIpAddress。" + Environment.NewLine +
                "对于 add_scl_program，ProjectPath 可以是完整的 .ap17/.ap16 项目文件路径，例如 D:\\\\desktop\\\\cs\\\\ai\\\\ai.ap17。如果用户只给项目文件夹，例如 D:\\\\desktop\\\\cs\\\\ai，请放入 ProjectDirectory。BlockKind 可为 FB、FC 或 OB，默认 FB。" + Environment.NewLine +
                "只新建 TIA 项目不需要 PLC/CPU 信息。除非用户明确要求添加或创建 PLC 设备，否则不要追问 PLC 型号、CPU 名称或 IP。" + Environment.NewLine +
                "创建 PLC 时，CpuTypeIdentifier 必须原样复制用户提供的值，例如 OrderNumber:6ES7 215-1AG40-0XB0/V4.5。不要编造订货号。" + Environment.NewLine +
                "如果用户一次请求多个块或多个步骤，仍然使用一次 add_scl_program 调用，并把完整需求放进 ProgramRequirement。不要说工具只能添加一个块。" + Environment.NewLine +
                "如果用户同一句话要求新建项目并写入/添加程序，使用 create_project_and_add_scl_program。" + Environment.NewLine +
                "示例：" + Environment.NewLine +
                "{\"Action\":\"use_tool\",\"ToolName\":\"create_tia_project\",\"ProjectDirectory\":\"D:\\\\desktop\\\\cs\",\"ProjectName\":\"ai\"}" + Environment.NewLine +
                "{\"Action\":\"use_tool\",\"ToolName\":\"add_plc_to_project\",\"ProjectPath\":\"D:\\\\desktop\\\\cs\\\\ai\\\\ai.ap17\",\"CpuTypeIdentifier\":\"OrderNumber:6ES7 215-1AG40-0XB0/V4.5\",\"CpuName\":\"PLC_1\",\"CpuIpAddress\":\"192.168.0.1\"}" + Environment.NewLine +
                "{\"Action\":\"use_tool\",\"ToolName\":\"create_project_and_add_scl_program\",\"ProjectDirectory\":\"D:\\\\desktop\\\\cs\",\"ProjectName\":\"ai\",\"BlockName\":\"FB_Jog\",\"BlockKind\":\"FB\",\"ProgramRequirement\":\"写一个点动程序：按钮 I0.0 控制指示灯 Q0.0\",\"MaxFixAttempts\":3}" + Environment.NewLine +
                "{\"Action\":\"use_tool\",\"ToolName\":\"add_scl_program\",\"ProjectPath\":\"D:\\\\desktop\\\\cs\\\\ai\\\\ai.ap17\",\"BlockName\":\"FB_Motor\",\"BlockKind\":\"FB\",\"ProgramRequirement\":\"写一个电机启动停止自保持程序\",\"MaxFixAttempts\":3}" + Environment.NewLine +
                "{\"Action\":\"use_tool\",\"ToolName\":\"add_tag_table\",\"TableName\":\"IO_Tags\",\"Tags\":[{\"Name\":\"Start\",\"DataTypeName\":\"Bool\",\"LogicalAddress\":\"%I0.0\"}]}" + Environment.NewLine +
                "如果不需要工具，输出：{\"Action\":\"chat\",\"Reply\":\"你的回复\"}";

            string content = await SendHistoryAsync(systemPrompt, history, 0.0, cancellationToken).ConfigureAwait(false);
            content = StripCodeFence(content);

            try
            {
                return serializer.Deserialize<ToolCallDecision>(content);
            }
            catch
            {
                return new ToolCallDecision { Action = "chat", Reply = content };
            }
        }

        public Task<string> CreateSclAsync(string userPrompt)
        {
            return CreateSclAsync(userPrompt, "AUTO");
        }

        public async Task<string> CreateSclAsync(string userPrompt, string blockKind)
        {
            return await SendChatAsync(BuildSystemPrompt(blockKind), userPrompt, 0.2).ConfigureAwait(false);
        }

        public async Task<string> CreateSclAsync(string userPrompt, string blockKind, CancellationToken cancellationToken)
        {
            return await SendChatAsync(BuildSystemPrompt(blockKind), userPrompt, 0.2, cancellationToken).ConfigureAwait(false);
        }

        public async Task<string> FixSclAsync(string originalRequirement, string blockKind, string previousCode, string compileLog)
        {
            return await FixSclAsync(originalRequirement, blockKind, previousCode, compileLog, CancellationToken.None).ConfigureAwait(false);
        }

        public async Task<string> FixSclAsync(string originalRequirement, string blockKind, string previousCode, string compileLog, CancellationToken cancellationToken)
        {
            string prompt =
                "原始需求：" + Environment.NewLine + originalRequirement + Environment.NewLine +
                "上一版 SCL 代码：" + Environment.NewLine + previousCode + Environment.NewLine +
                "TIA 编译/生成日志：" + Environment.NewLine + compileLog + Environment.NewLine +
                "只返回修正后的完整 SCL 源码。";

            return await SendChatAsync(BuildSystemPrompt(blockKind), prompt, 0.1, cancellationToken).ConfigureAwait(false);
        }

        private async Task<string> SendChatAsync(string systemPrompt, string userPrompt, double temperature)
        {
            return await SendChatAsync(systemPrompt, userPrompt, temperature, CancellationToken.None).ConfigureAwait(false);
        }

        private async Task<string> SendChatAsync(string systemPrompt, string userPrompt, double temperature, CancellationToken cancellationToken)
        {
            var messages = new List<object>
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt }
            };

            return await SendMessagesAsync(messages, temperature, cancellationToken).ConfigureAwait(false);
        }

        private async Task<string> SendHistoryAsync(string systemPrompt, IEnumerable<ChatMessage> history, double temperature)
        {
            return await SendHistoryAsync(systemPrompt, history, temperature, CancellationToken.None).ConfigureAwait(false);
        }

        private async Task<string> SendHistoryAsync(string systemPrompt, IEnumerable<ChatMessage> history, double temperature, CancellationToken cancellationToken)
        {
            var messages = new List<object>();
            messages.Add(new { role = "system", content = systemPrompt });

            foreach (ChatMessage message in history)
            {
                if (message == null || string.IsNullOrWhiteSpace(message.Content))
                {
                    continue;
                }

                string role = message.Role == "assistant" ? "assistant" : "user";
                messages.Add(new { role = role, content = message.Content });
            }

            return await SendMessagesAsync(messages, temperature, cancellationToken).ConfigureAwait(false);
        }

        private async Task<string> SendMessagesAsync(List<object> messages, double temperature)
        {
            return await SendMessagesAsync(messages, temperature, CancellationToken.None).ConfigureAwait(false);
        }

        private async Task<string> SendMessagesAsync(List<object> messages, double temperature, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException("Please configure DeepSeek API Key first.");
            }

            var request = new
            {
                model = model,
                messages = messages.ToArray(),
                stream = false,
                temperature = temperature
            };

            string requestJson = serializer.Serialize(request);

            using (var httpClient = new HttpClient())
            using (var content = new StringContent(requestJson, Encoding.UTF8, "application/json"))
            {
                httpClient.Timeout = TimeSpan.FromMinutes(3);
                httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

                var response = await httpClient.PostAsync(baseUrl + "/chat/completions", content, cancellationToken).ConfigureAwait(false);
                string responseText = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException("DeepSeek request failed: " + (int)response.StatusCode + Environment.NewLine + responseText);
                }

                return ExtractContent(responseText);
            }
        }

        private string ExtractContent(string responseText)
        {
            var root = serializer.DeserializeObject(responseText) as Dictionary<string, object>;
            if (root == null || !root.ContainsKey("choices"))
            {
                throw new InvalidOperationException("DeepSeek response format is not recognized.");
            }

            var choices = root["choices"] as object[];
            if (choices == null || choices.Length == 0)
            {
                throw new InvalidOperationException("DeepSeek returned no choices.");
            }

            var firstChoice = choices[0] as Dictionary<string, object>;
            var message = firstChoice != null && firstChoice.ContainsKey("message")
                ? firstChoice["message"] as Dictionary<string, object>
                : null;

            if (message == null || !message.ContainsKey("content"))
            {
                throw new InvalidOperationException("DeepSeek response has no message.content.");
            }

            return StripCodeFence(Convert.ToString(message["content"]));
        }

        private static string StripCodeFence(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            string trimmed = text.Trim();
            if (!trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                return trimmed;
            }

            int firstLineEnd = trimmed.IndexOf('\n');
            int lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
            if (firstLineEnd >= 0 && lastFence > firstLineEnd)
            {
                return trimmed.Substring(firstLineEnd + 1, lastFence - firstLineEnd - 1).Trim();
            }

            return trimmed.Trim('`').Trim();
        }

        private static string BuildSystemPrompt(string blockKind)
        {
            string kind = string.IsNullOrWhiteSpace(blockKind) ? "AUTO" : blockKind.Trim().ToUpperInvariant();
            return
                "你是一名资深 Siemens S7-1200/S7-1500 PLC 工程师。请生成可导入 TIA Portal 的 SCL 源码。" + Environment.NewLine +
                "只输出原始 SCL/ST 代码，不要输出 Markdown，不要解释。" + Environment.NewLine +
                "目标块类型：" + kind + "。" + Environment.NewLine +
                "规则：" + Environment.NewLine +
                "1. 保留用户或工具提示中的块名。PLC 变量必须使用提示词中带双引号的准确变量名，即使变量名是中文也要原样使用。" + Environment.NewLine +
                "2. FB/FC 使用 VERSION : 0.1，并写出有效的 VAR_INPUT/VAR_OUTPUT/VAR 区域。如果请求 FB/FC，也必须包含 ORGANIZATION_BLOCK \"Main\"，在 OB1 入口中调用该 FB/FC。" + Environment.NewLine +
                "3. 你唯一可以输出的组织块是 ORGANIZATION_BLOCK \"Main\"。不要创建以 FB/FC 名称或需求名称命名的组织块。" + Environment.NewLine +
                "4. 如果用户请求多个块，请返回一个完整的 SCL 外部源，包含所有需要的 FUNCTION_BLOCK、FUNCTION、DATA_BLOCK 和 Main 块。" + Environment.NewLine +
                "5. 只使用 TIA 支持的数据类型，例如 Bool、Int、Real、Time、DInt。" + Environment.NewLine +
                "6. 代码必须能通过 PlcExternalSource.GenerateBlocksFromSource 生成块。";
        }
    }
}
