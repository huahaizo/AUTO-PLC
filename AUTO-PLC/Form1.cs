using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AUTO_PLC
{
    public partial class Form1 : Form
    {
        private AutoPlcSettings settings;
        private ChatDatabase chatDatabase;
        private ChatSession currentSession;
        private FlowLayoutPanel sessionPanel;
        private FlowLayoutPanel messageList;
        private TextBox txtInput;
        private Button btnSend;
        private Button btnSelectProject;
        private CheckBox chkOpenTiaUi;
        private Button btnSettings;
        private Button btnNewChat;
        private Button btnPlugins;
        private Button btnAutomation;
        private Label lblSelectedProject;
        private Label lblTitle;
        private CancellationTokenSource activeCancellation;
        private bool isWorking;
        private bool isRenderingMessages;

        public Form1()
        {
            InitializeComponent();
            settings = AutoPlcSettings.Load();
            chatDatabase = new ChatDatabase(settings.ChatFolder);
            FormClosing += (s, e) => TiaAutomationService.ShutdownSharedPortal();
            BuildUi();
            ApplyWindowIcon();
            LoadSessions();
        }

        private void BuildUi()
        {
            Text = "AUTO-PLC";
            Width = 1040;
            Height = 720;
            MinimumSize = new Size(860, 560);
            BackColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 9F);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 270));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(root);
            root.Controls.Add(BuildSidebar(), 0, 0);
            root.Controls.Add(BuildChatArea(), 1, 0);
            Resize += (s, e) => RerenderMessagesForCurrentWidth();
        }

        private Control BuildSidebar()
        {
            var sidebar = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(247, 247, 247),
                RowCount = 8,
                Padding = new Padding(10)
            };
            sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));

            btnNewChat = MakeSideButton("新对话");
            btnNewChat.Click += (s, e) => CreateNewSession();
            sidebar.Controls.Add(btnNewChat, 0, 0);
            sidebar.Controls.Add(MakeSideButton("搜索"), 0, 1);

            btnPlugins = MakeSideButton("插件");
            btnPlugins.Click += (s, e) => ShowPluginsDialog();
            sidebar.Controls.Add(btnPlugins, 0, 2);

            btnAutomation = MakeSideButton("自动化");
            btnAutomation.Click += (s, e) => ShowAutomationDialog();
            sidebar.Controls.Add(btnAutomation, 0, 3);
            sidebar.Controls.Add(new Label { Text = "项目", Dock = DockStyle.Fill, ForeColor = Color.Gray, TextAlign = ContentAlignment.MiddleLeft }, 0, 4);

            sessionPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = Color.FromArgb(247, 247, 247)
            };
            sidebar.Controls.Add(sessionPanel, 0, 5);
            sidebar.Controls.Add(new Label { Text = "每个对话独立保存", Dock = DockStyle.Fill, ForeColor = Color.Gray }, 0, 6);

            btnSettings = MakeSideButton("设置");
            btnSettings.Click += (s, e) => ShowSettingsDialog();
            sidebar.Controls.Add(btnSettings, 0, 7);
            return sidebar;
        }

        private Control BuildChatArea()
        {
            var chat = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, BackColor = Color.White };
            chat.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            chat.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            chat.RowStyles.Add(new RowStyle(SizeType.Absolute, 146));

            var header = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
            lblTitle = new Label
            {
                Text = "AUTO-PLC",
                Dock = DockStyle.Fill,
                Font = new Font(Font, FontStyle.Bold),
                Padding = new Padding(22, 0, 0, 0),
                TextAlign = ContentAlignment.MiddleLeft
            };
            header.Controls.Add(lblTitle);
            chat.Controls.Add(header, 0, 0);

            messageList = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(30, 18, 30, 18),
                BackColor = Color.White
            };
            messageList.SizeChanged += (s, e) => RerenderMessagesForCurrentWidth();
            chat.Controls.Add(messageList, 0, 1);

            var inputWrap = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                RowCount = 2,
                Padding = new Padding(30, 8, 30, 18),
                BackColor = Color.White
            };
            inputWrap.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            inputWrap.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var projectBar = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                BackColor = Color.White
            };
            projectBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
            projectBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
            projectBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            chkOpenTiaUi = new CheckBox
            {
                Text = "打开博图界面",
                Dock = DockStyle.Fill,
                Checked = settings.StartTiaWithUserInterface,
                TextAlign = ContentAlignment.MiddleLeft
            };
            chkOpenTiaUi.CheckedChanged += (s, e) =>
            {
                bool oldValue = settings.StartTiaWithUserInterface;
                settings.StartTiaWithUserInterface = chkOpenTiaUi.Checked;
                settings.Save();
                if (oldValue != settings.StartTiaWithUserInterface)
                {
                    TiaAutomationService.ShutdownSharedPortal();
                }
            };

            btnSelectProject = new Button
            {
                Text = "选择项目文件",
                Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat
            };
            btnSelectProject.FlatAppearance.BorderColor = Color.FromArgb(210, 210, 210);
            btnSelectProject.Click += (s, e) => SelectProjectFile();

            lblSelectedProject = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.DimGray,
                Padding = new Padding(8, 0, 0, 0),
                AutoEllipsis = true
            };
            UpdateSelectedProjectLabel();
            projectBar.Controls.Add(chkOpenTiaUi, 0, 0);
            projectBar.Controls.Add(btnSelectProject, 1, 0);
            projectBar.Controls.Add(lblSelectedProject, 2, 0);

            var inputBox = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                Padding = new Padding(14, 10, 10, 10),
                BackColor = Color.FromArgb(250, 250, 250)
            };
            inputBox.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            inputBox.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 54));

            txtInput = new TextBox
            {
                BorderStyle = BorderStyle.None,
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                WordWrap = true,
                Font = new Font("Microsoft YaHei UI", 10F),
                BackColor = Color.FromArgb(250, 250, 250)
            };
            txtInput.KeyDown += InputKeyDown;

            btnSend = new Button { Text = "发送", Dock = DockStyle.Fill };
            btnSend.Click += async (s, e) =>
            {
                if (isWorking)
                {
                    StopCurrentWork();
                }
                else
                {
                    await SendCurrentMessageAsync();
                }
            };
            inputBox.Controls.Add(txtInput, 0, 0);
            inputBox.Controls.Add(btnSend, 1, 0);
            inputWrap.Controls.Add(projectBar, 0, 0);
            inputWrap.Controls.Add(inputBox, 0, 1);
            chat.Controls.Add(inputWrap, 0, 2);
            return chat;
        }

        private Button MakeSideButton(string text)
        {
            return new Button
            {
                Text = text,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(247, 247, 247),
                FlatAppearance = { BorderSize = 0 }
            };
        }

        private void ApplyWindowIcon()
        {
            try
            {
                Icon icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (icon != null)
                {
                    Icon = icon;
                }
            }
            catch
            {
            }
        }

        private void LoadSessions()
        {
            List<ChatSession> sessions = chatDatabase.LoadAll();
            if (sessions.Count == 0)
            {
                sessions.Add(chatDatabase.CreateNew());
            }

            RenderSessionList(sessions);
            SelectSession(sessions[0]);
        }

        private void RenderSessionList(List<ChatSession> sessions)
        {
            sessionPanel.Controls.Clear();
            foreach (ChatSession session in sessions)
            {
                AddSessionRow(session);
            }
        }

        private void AddSessionRow(ChatSession session)
        {
            var row = new TableLayoutPanel
            {
                Width = 230,
                Height = 34,
                ColumnCount = 2,
                BackColor = session == currentSession ? Color.FromArgb(232, 232, 232) : Color.FromArgb(247, 247, 247),
                Tag = session,
                Margin = new Padding(0, 2, 0, 2)
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34));

            var title = new Label
            {
                Text = session.Title,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 0, 0),
                Tag = session
            };
            title.Click += (s, e) => SelectSession((ChatSession)((Control)s).Tag);
            row.Click += (s, e) => SelectSession((ChatSession)((Control)s).Tag);

            var menu = new Button
            {
                Text = "...",
                Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat,
                Tag = session
            };
            menu.FlatAppearance.BorderSize = 0;
            menu.Click += (s, e) => DeleteSession((ChatSession)((Control)s).Tag);

            row.Controls.Add(title, 0, 0);
            row.Controls.Add(menu, 1, 0);
            sessionPanel.Controls.Add(row);
        }

        private void SelectSession(ChatSession session)
        {
            currentSession = session;
            RenderSession();
            RenderSessionList(chatDatabase.LoadAll());
            UpdateSelectedProjectLabel();
        }

        private void CreateNewSession()
        {
            ChatSession session = chatDatabase.CreateNew();
            SelectSession(session);
        }

        private void DeleteSession(ChatSession session)
        {
            if (session == null)
            {
                return;
            }

            DialogResult result = MessageBox.Show("删除这个对话？", "确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (result != DialogResult.Yes)
            {
                return;
            }

            chatDatabase.Delete(session.Id);
            List<ChatSession> sessions = chatDatabase.LoadAll();
            if (sessions.Count == 0)
            {
                sessions.Add(chatDatabase.CreateNew());
            }

            RenderSessionList(sessions);
            SelectSession(sessions[0]);
        }

        private void RenderSession()
        {
            messageList.Controls.Clear();
            lblTitle.Text = currentSession == null ? "新对话" : currentSession.Title;

            if (currentSession == null || currentSession.Messages.Count == 0)
            {
                AddAssistantBubble("你好，我已就绪。先在设置里填写 API Key，然后开始对话。");
                return;
            }

            foreach (ChatMessage message in currentSession.Messages)
            {
                if (message.Role == "assistant")
                {
                    AddAssistantBubble(message.Content);
                }
                else
                {
                    AddUserBubble(message.Content);
                }
            }
        }

        private async void InputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter && !e.Shift)
            {
                e.SuppressKeyPress = true;
                await SendCurrentMessageAsync();
            }
        }

        private async Task SendCurrentMessageAsync()
        {
            if (isWorking)
            {
                StopCurrentWork();
                return;
            }

            string text = txtInput.Text.Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            if (currentSession == null)
            {
                CreateNewSession();
            }

            txtInput.Clear();
            currentSession.Messages.Add(new ChatMessage("user", text));
            UpdateTitleFromFirstMessage();
            chatDatabase.Save(currentSession);
            AddUserBubble(text);
            RenderSessionList(chatDatabase.LoadAll());
            activeCancellation = new CancellationTokenSource();
            CancellationToken cancellationToken = activeCancellation.Token;
            SetBusy(true);

            try
            {
                string toolText = BuildToolText(text);
                ToolCallDecision decision;
                bool directTool = LocalToolRouter.TryCreateDirectPlcDecision(toolText, GetCurrentProjectPath(), out decision);
                var client = new DeepSeekClient(settings.ApiKey, settings.BaseUrl, settings.Model);
                if (!directTool)
                {
                    List<ChatMessage> decisionMessages = BuildDecisionMessages(toolText);
                    decision = await client.DecideToolAsync(decisionMessages, cancellationToken);
                }
                string reply;

                if (decision != null && decision.Action == "use_tool")
                {
                    ApplySelectedProject(decision);
                    string executionText = BuildExecutionToolText(toolText, decision, text);
                    LocalToolResult toolResult = await new LocalToolRouter(settings).ExecuteAsync(decision, executionText, client, cancellationToken);
                    reply = toolResult.Message;
                    ApplyToolProjectPath(toolResult);
                }
                else
                {
                    reply = decision != null && !string.IsNullOrWhiteSpace(decision.Reply)
                        ? decision.Reply
                        : await client.ChatAsync(currentSession.Messages, cancellationToken);
                }

                currentSession.Messages.Add(new ChatMessage("assistant", reply));
                chatDatabase.Save(currentSession);
                AddAssistantBubble(reply);
            }
            catch (OperationCanceledException)
            {
                string stopped = "已停止";
                currentSession.Messages.Add(new ChatMessage("assistant", stopped));
                chatDatabase.Save(currentSession);
                AddAssistantBubble(stopped);
            }
            catch (Exception ex)
            {
                string error = "出错：" + ex.Message;
                currentSession.Messages.Add(new ChatMessage("assistant", error));
                chatDatabase.Save(currentSession);
                AddAssistantBubble(error);
            }
            finally
            {
                if (activeCancellation != null)
                {
                    activeCancellation.Dispose();
                    activeCancellation = null;
                }
                SetBusy(false);
            }
        }

        private void StopCurrentWork()
        {
            if (activeCancellation != null && !activeCancellation.IsCancellationRequested)
            {
                activeCancellation.Cancel();
            }
        }

        private void UpdateTitleFromFirstMessage()
        {
            if (currentSession == null || currentSession.Messages.Count != 1)
            {
                return;
            }

            string text = currentSession.Messages[0].Content.Trim().Replace("\r", " ").Replace("\n", " ");
            if (text.Length > 18)
            {
                text = text.Substring(0, 18) + "...";
            }

            currentSession.Title = text;
            lblTitle.Text = text;
        }

        private void AddUserBubble(string text)
        {
            AddBubble("我", text, Color.FromArgb(16, 247, 201), true);
        }

        private void AddAssistantBubble(string text)
        {
            AddBubble("AUTO-PLC", text, Color.FromArgb(153,255,255), false);
        }

        private void AddBubble(string role, string text, Color color, bool alignRight)
        {
            int listWidth = Math.Max(420, messageList.ClientSize.Width - messageList.Padding.Left - messageList.Padding.Right - 24);
            int maxBubbleWidth = alignRight ? (int)(listWidth * 0.72) : (int)(listWidth * 0.88);
            int bubbleWidth = Math.Max(320, Math.Min(listWidth, maxBubbleWidth));
            var panel = new Panel
            {
                Width = listWidth,
                AutoSize = false,
                Padding = new Padding(0, 6, 0, 6),
                BackColor = Color.White
            };
            int bubbleLeft = alignRight ? Math.Max(0, listWidth - bubbleWidth) : 0;
            var bubblePanel = new Panel
            {
                Width = bubbleWidth,
                Left = bubbleLeft,
                Top = 6,
                BackColor = color
            };
            var roleLabel = new Label
            {
                AutoSize = false,
                Width = bubbleWidth - 28,
                Height = 20,
                Left = 14,
                Top = 8,
                Text = role,
                BackColor = color,
                TextAlign = alignRight ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft,
                Font = new Font("Microsoft YaHei UI", 10F)
            };
            var label = new Label
            {
                AutoSize = false,
                Width = bubbleWidth - 28,
                Left = 14,
                Top = 30,
                Text = text,
                Padding = new Padding(0, 0, 0, 14),
                BackColor = color,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Microsoft YaHei UI", 10F)
            };

            Size preferred = TextRenderer.MeasureText(label.Text, label.Font, new Size(bubbleWidth - 56, 0), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
            label.Height = Math.Max(28, preferred.Height + 18);
            bubblePanel.Height = label.Top + label.Height + 10;
            panel.Height = bubblePanel.Height + 12;
            bubblePanel.Anchor = alignRight ? AnchorStyles.Top | AnchorStyles.Right : AnchorStyles.Top | AnchorStyles.Left;
            bubblePanel.Controls.Add(roleLabel);
            bubblePanel.Controls.Add(label);
            panel.Controls.Add(bubblePanel);
            messageList.Controls.Add(panel);
            messageList.ScrollControlIntoView(panel);
        }

        private void RerenderMessagesForCurrentWidth()
        {
            if (isRenderingMessages || currentSession == null || messageList == null || messageList.Controls.Count == 0)
            {
                return;
            }

            isRenderingMessages = true;
            try
            {
                RenderSession();
            }
            finally
            {
                isRenderingMessages = false;
            }
        }

        private void SetBusy(bool busy)
        {
            isWorking = busy;
            btnSend.Enabled = true;
            btnSend.Text = busy ? "取消" : "发送";
            txtInput.Enabled = !busy;
            btnSelectProject.Enabled = !busy;
            chkOpenTiaUi.Enabled = !busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        private void SelectProjectFile()
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = "选择博图项目文件";
                dialog.Filter = "TIA Portal project (*.ap17;*.ap16;*.ap15)|*.ap17;*.ap16;*.ap15|All files (*.*)|*.*";
                dialog.CheckFileExists = true;
                dialog.Multiselect = false;

                string currentProjectPath = GetCurrentProjectPath();
                if (!string.IsNullOrWhiteSpace(currentProjectPath))
                {
                    string folder = Path.GetDirectoryName(currentProjectPath);
                    if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
                    {
                        dialog.InitialDirectory = folder;
                    }
                }

                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                if (currentSession == null)
                {
                    CreateNewSession();
                }

                currentSession.ProjectPath = dialog.FileName;
                chatDatabase.Save(currentSession);
                UpdateSelectedProjectLabel();
                AddAssistantBubble("已选择项目：" + dialog.FileName);
            }
        }

        private void UpdateSelectedProjectLabel()
        {
            if (lblSelectedProject == null)
            {
                return;
            }

            string projectPath = GetCurrentProjectPath();
            lblSelectedProject.Text = string.IsNullOrWhiteSpace(projectPath)
                ? "未选择项目，可以直接说程序要求"
                : projectPath;
        }

        private string BuildToolText(string userText)
        {
            string projectPath = GetCurrentProjectPath();
            if (string.IsNullOrWhiteSpace(projectPath))
            {
                return userText;
            }

            return "已选择博图项目文件：" + projectPath + Environment.NewLine + userText;
        }

        private string BuildExecutionToolText(string toolText, ToolCallDecision decision, string currentText)
        {
            var parts = new List<string>();
            string projectPath = GetCurrentProjectPath();
            if (!string.IsNullOrWhiteSpace(projectPath))
            {
                parts.Add("已选择博图项目文件：" + projectPath);
            }

            if (IsShortFollowUpText(currentText) && currentSession != null)
            {
                foreach (ChatMessage message in currentSession.Messages)
                {
                    if (message != null &&
                        message.Role == "user" &&
                        !string.IsNullOrWhiteSpace(message.Content) &&
                        IsProgramRequestText(message.Content))
                    {
                        parts.Add(message.Content);
                    }
                }
            }

            if (decision != null && !string.IsNullOrWhiteSpace(decision.ProgramRequirement))
            {
                parts.Add(decision.ProgramRequirement);
            }

            if (!string.IsNullOrWhiteSpace(toolText))
            {
                parts.Add(toolText);
            }

            return string.Join(Environment.NewLine, parts);
        }

        private List<ChatMessage> BuildDecisionMessages(string toolText)
        {
            var messages = new List<ChatMessage>();
            messages.Add(new ChatMessage("user", toolText));
            return messages;
        }

        private void ApplySelectedProject(ToolCallDecision decision)
        {
            string projectPath = GetCurrentProjectPath();
            if (decision == null || string.IsNullOrWhiteSpace(projectPath))
            {
                return;
            }

            decision.ProjectPath = projectPath;
        }

        private string GetCurrentProjectPath()
        {
            return currentSession == null ? string.Empty : currentSession.ProjectPath;
        }

        private void ApplyToolProjectPath(LocalToolResult toolResult)
        {
            if (toolResult == null || string.IsNullOrWhiteSpace(toolResult.ProjectPath))
            {
                return;
            }

            if (currentSession == null)
            {
                return;
            }

            currentSession.ProjectPath = toolResult.ProjectPath;
            chatDatabase.Save(currentSession);
            UpdateSelectedProjectLabel();
        }

        private static bool IsProgramRequestText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            return text.Contains("程序")
                || text.Contains("控制要求")
                || text.Contains("按钮")
                || text.Contains("指示灯")
                || text.IndexOf("FB", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("FC", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("DB", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsShortFollowUpText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            string trimmed = text.Trim();
            return trimmed.Length <= 20 &&
                (trimmed.Contains("按上面")
                || trimmed.Contains("按刚才")
                || trimmed.Contains("就这样")
                || trimmed.Contains("就按")
                || trimmed.Contains("继续")
                || trimmed.Contains("可以")
                || trimmed.Contains("行")
                || trimmed.Contains("ok"));
        }

        private void ShowPluginsDialog()
        {
            string text = "当前可用的本地工具：" + Environment.NewLine + Environment.NewLine +
                string.Join(Environment.NewLine, LocalToolRouter.GetToolNames());
            MessageBox.Show(text, "插件", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void ShowAutomationDialog()
        {
            using (var dialog = new Form())
            {
                dialog.Text = "添加设备";
                dialog.Width = 860;
                dialog.Height = 600;
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.Font = Font;

                var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(14) };
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 330));
                root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));

                root.Controls.Add(new Label
                {
                    Text = "PLC 型号、版本和订货号",
                    Dock = DockStyle.Fill,
                    Font = new Font(Font, FontStyle.Bold),
                    TextAlign = ContentAlignment.MiddleLeft
                }, 0, 0);

                var selector = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
                selector.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
                selector.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));

                TreeView plcTree = new TreeView { Dock = DockStyle.Fill, HideSelection = false };
                List<PlcCatalogItem> catalog = GetPlcCatalog();
                BuildPlcTree(plcTree, catalog);
                selector.Controls.Add(plcTree, 0, 0);

                var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 7, Padding = new Padding(10, 0, 0, 0) };
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

                TextBox selectedCpu = new TextBox { Dock = DockStyle.Fill, ReadOnly = true };
                ComboBox versionList = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };

                TextBox plcName = new TextBox { Dock = DockStyle.Fill, Text = "PLC_1" };
                TextBox plcIp = new TextBox { Dock = DockStyle.Fill, Text = "192.168.0.1" };
                TextBox projectPath = new TextBox { Dock = DockStyle.Fill, Text = GetCurrentProjectPath() };
                TextBox customType = new TextBox { Dock = DockStyle.Fill };
                TextBox customDisplay = new TextBox { Dock = DockStyle.Fill };

                AddAutomationRow(grid, 0, "已选 CPU", selectedCpu);
                AddAutomationRow(grid, 1, "版本/订货号", versionList);
                AddAutomationRow(grid, 2, "自定义类型标识", customType);
                AddAutomationRow(grid, 3, "自定义名称", customDisplay);
                AddAutomationRow(grid, 4, "PLC 名称", plcName);
                AddAutomationRow(grid, 5, "IP 地址", plcIp);
                AddAutomationRow(grid, 6, "项目文件", projectPath);
                selector.Controls.Add(grid, 1, 0);
                root.Controls.Add(selector, 0, 1);

                TextBox preview = new TextBox
                {
                    Dock = DockStyle.Fill,
                    Multiline = true,
                    ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical,
                    BackColor = Color.White
                };
                root.Controls.Add(preview, 0, 2);

                Action updatePreview = () =>
                {
                    var item = versionList.SelectedItem as PlcCatalogItem;
                    preview.Text = BuildPlcCopyText(item, plcName.Text, plcIp.Text, projectPath.Text, customType.Text, customDisplay.Text);
                };

                Action updateVersionList = () =>
                {
                    versionList.Items.Clear();
                    var selectedGroup = plcTree.SelectedNode == null ? null : plcTree.SelectedNode.Tag as List<PlcCatalogItem>;
                    if (selectedGroup == null || selectedGroup.Count == 0)
                    {
                        selectedCpu.Text = string.Empty;
                        updatePreview();
                        return;
                    }

                    selectedCpu.Text = selectedGroup[0].DisplayName;
                    foreach (PlcCatalogItem item in selectedGroup)
                    {
                        versionList.Items.Add(item);
                    }
                    versionList.SelectedIndex = 0;
                    updatePreview();
                };

                plcTree.AfterSelect += (s, e) => updateVersionList();
                versionList.SelectedIndexChanged += (s, e) => updatePreview();
                customType.TextChanged += (s, e) => updatePreview();
                customDisplay.TextChanged += (s, e) => updatePreview();
                plcName.TextChanged += (s, e) => updatePreview();
                plcIp.TextChanged += (s, e) => updatePreview();
                projectPath.TextChanged += (s, e) => updatePreview();
                SelectFirstCpuNode(plcTree);
                updateVersionList();

                var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
                var close = new Button { Text = "关闭", Width = 90, DialogResult = DialogResult.Cancel };
                var addPlc = new Button { Text = "添加 PLC", Width = 110 };
                addPlc.Click += async (s, e) =>
                {
                    var item = versionList.SelectedItem as PlcCatalogItem;
                    string customTypeText = customType.Text.Trim();
                    string typeIdentifier = IsValidCpuTypeIdentifier(customTypeText)
                        ? NormalizeCpuTypeIdentifier(customTypeText)
                        : (item == null ? string.Empty : item.TypeIdentifier);
                    string effectivePlcName = plcName.Text.Trim();
                    if ((string.IsNullOrWhiteSpace(effectivePlcName) || string.Equals(effectivePlcName, "PLC_1", StringComparison.OrdinalIgnoreCase)) &&
                        !string.IsNullOrWhiteSpace(customTypeText) &&
                        !IsValidCpuTypeIdentifier(customTypeText))
                    {
                        effectivePlcName = customTypeText;
                    }
                    string targetProjectPath = projectPath.Text.Trim();
                    if (string.IsNullOrWhiteSpace(targetProjectPath))
                    {
                        MessageBox.Show("请先选择或填写项目文件路径。", "自动化", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    if (!IsValidCpuTypeIdentifier(typeIdentifier))
                    {
                        MessageBox.Show("请选择一个 CPU 型号，或填写类似 OrderNumber:6ES7 215-1AG40-0XB0/V4.5 的类型标识。PLC 名称请填在“PLC 名称”里。", "自动化", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    var decision = new ToolCallDecision
                    {
                        Action = "use_tool",
                        ToolName = "add_plc_to_project",
                        ProjectPath = targetProjectPath,
                        CpuName = string.IsNullOrWhiteSpace(effectivePlcName) ? "PLC_1" : effectivePlcName,
                        CpuIpAddress = string.IsNullOrWhiteSpace(plcIp.Text) ? "192.168.0.1" : plcIp.Text.Trim(),
                        CpuTypeIdentifier = typeIdentifier
                    };

                    addPlc.Enabled = false;
                    Cursor = Cursors.WaitCursor;
                    try
                    {
                        var result = await new LocalToolRouter(settings).ExecuteAsync(
                            decision,
                            string.Empty,
                            new DeepSeekClient(settings.ApiKey, settings.BaseUrl, settings.Model),
                            CancellationToken.None);

                        if (currentSession == null)
                        {
                            CreateNewSession();
                        }
                        currentSession.ProjectPath = targetProjectPath;
                        chatDatabase.Save(currentSession);
                        UpdateSelectedProjectLabel();

                        string message = string.IsNullOrWhiteSpace(result.Message) ? "PLC 已添加。" : result.Message;
                        AddAssistantBubble(message);
                        MessageBox.Show(message, "自动化", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("添加 PLC 失败：" + ex.Message, "自动化", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    finally
                    {
                        Cursor = Cursors.Default;
                        addPlc.Enabled = true;
                    }
                };
                buttons.Controls.Add(close);
                buttons.Controls.Add(addPlc);
                root.Controls.Add(buttons, 0, 3);

                dialog.Controls.Add(root);
                dialog.CancelButton = close;
                dialog.ShowDialog(this);
            }
        }

        private static void AddAutomationRow(TableLayoutPanel grid, int row, string label, Control control)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            grid.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, row);
            grid.Controls.Add(control, 1, row);
        }

        private static void BuildPlcTree(TreeView tree, List<PlcCatalogItem> catalog)
        {
            tree.Nodes.Clear();
            TreeNode root = tree.Nodes.Add("控制器");

            foreach (PlcCatalogItem item in catalog)
            {
                TreeNode familyNode = GetOrCreateChild(root, item.Family);
                TreeNode cpuFolder = GetOrCreateChild(familyNode, "CPU");
                TreeNode cpuNode = GetOrCreateChild(cpuFolder, item.DisplayName);
                TreeNode orderNode = GetOrCreateChild(cpuNode, item.OrderNumber);
                var versions = orderNode.Tag as List<PlcCatalogItem>;
                if (versions == null)
                {
                    versions = new List<PlcCatalogItem>();
                    orderNode.Tag = versions;
                }
                versions.Add(item);
            }

            root.Expand();
            foreach (TreeNode familyNode in root.Nodes)
            {
                familyNode.Expand();
                foreach (TreeNode cpuFolder in familyNode.Nodes)
                {
                    cpuFolder.Expand();
                }
            }
        }

        private static TreeNode GetOrCreateChild(TreeNode parent, string text)
        {
            foreach (TreeNode node in parent.Nodes)
            {
                if (string.Equals(node.Text, text, StringComparison.OrdinalIgnoreCase))
                {
                    return node;
                }
            }

            return parent.Nodes.Add(text);
        }

        private static void SelectFirstCpuNode(TreeView tree)
        {
            foreach (TreeNode familyNode in tree.Nodes[0].Nodes)
            {
                foreach (TreeNode cpuFolder in familyNode.Nodes)
                {
                    foreach (TreeNode cpuNode in cpuFolder.Nodes)
                    {
                        if (cpuNode.Nodes.Count > 0)
                        {
                            tree.SelectedNode = cpuNode.Nodes[0];
                            tree.SelectedNode.EnsureVisible();
                            return;
                        }
                    }
                }
            }
        }

        private static string BuildPlcCopyText(PlcCatalogItem item, string plcName, string plcIp, string projectPath, string customTypeIdentifier, string customDisplayName)
        {
            if (item == null)
            {
                return string.Empty;
            }

            bool useCustom = IsValidCpuTypeIdentifier(customTypeIdentifier);
            string displayName = useCustom
                ? (string.IsNullOrWhiteSpace(customDisplayName) ? "自定义 PLC" : customDisplayName.Trim())
                : item.DisplayName;
            string typeIdentifier = useCustom ? NormalizeCpuTypeIdentifier(customTypeIdentifier) : item.TypeIdentifier;
            string orderNumber = useCustom ? ExtractOrderNumberFromTypeIdentifier(typeIdentifier) : item.OrderNumber;
            string version = useCustom ? ExtractVersionFromTypeIdentifier(typeIdentifier) : item.Version;
            string effectivePlcName = plcName;
            if ((string.IsNullOrWhiteSpace(effectivePlcName) || string.Equals(effectivePlcName.Trim(), "PLC_1", StringComparison.OrdinalIgnoreCase)) &&
                !string.IsNullOrWhiteSpace(customTypeIdentifier) &&
                !useCustom)
            {
                effectivePlcName = customTypeIdentifier.Trim();
            }

            var builder = new System.Text.StringBuilder();
            builder.AppendLine("帮我在当前选择的博图 V17 项目中新建 PLC。");
            if (!string.IsNullOrWhiteSpace(projectPath))
            {
                builder.AppendLine("项目文件：" + projectPath.Trim());
            }
            builder.AppendLine("PLC 名称：" + (string.IsNullOrWhiteSpace(effectivePlcName) ? "PLC_1" : effectivePlcName.Trim()));
            builder.AppendLine("PLC IP 地址：" + (string.IsNullOrWhiteSpace(plcIp) ? "192.168.0.1" : plcIp.Trim()));
            builder.AppendLine("PLC 类型：" + displayName);
            builder.AppendLine("订货号：" + orderNumber);
            builder.AppendLine("版本：" + version);
            builder.AppendLine("CPU 类型标识：" + typeIdentifier);
            return builder.ToString().Trim();
        }

        private static string ExtractOrderNumberFromTypeIdentifier(string typeIdentifier)
        {
            if (string.IsNullOrWhiteSpace(typeIdentifier))
            {
                return string.Empty;
            }

            string value = typeIdentifier.Trim();
            int start = value.IndexOf("OrderNumber:", StringComparison.OrdinalIgnoreCase);
            if (start >= 0)
            {
                value = value.Substring(start + "OrderNumber:".Length);
            }

            int slash = value.IndexOf('/');
            return slash >= 0 ? value.Substring(0, slash).Trim() : value.Trim();
        }

        private static string ExtractVersionFromTypeIdentifier(string typeIdentifier)
        {
            if (string.IsNullOrWhiteSpace(typeIdentifier))
            {
                return string.Empty;
            }

            int slash = typeIdentifier.LastIndexOf('/');
            return slash >= 0 && slash + 1 < typeIdentifier.Length ? typeIdentifier.Substring(slash + 1).Trim() : string.Empty;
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

        private static List<PlcCatalogItem> GetPlcCatalog()
        {
            var items = new List<PlcCatalogItem>();
            string[] s71200Versions = new[] { "V4.5", "V4.4", "V4.3", "V4.2" };
            string[] s71500Versions = new[] { "V2.9", "V2.8", "V2.6" };

            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1211C AC/DC/Rly", "6ES7 211-1BE40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1211C DC/DC/DC", "6ES7 211-1AE40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1211C DC/DC/Rly", "6ES7 211-1HE40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1212C AC/DC/Rly", "6ES7 212-1BE40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1212C DC/DC/DC", "6ES7 212-1AE40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1212C DC/DC/Rly", "6ES7 212-1HE40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1214C AC/DC/Rly", "6ES7 214-1BE30-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1214C AC/DC/Rly", "6ES7 214-1BG31-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1214C AC/DC/Rly", "6ES7 214-1BG40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1214C DC/DC/DC", "6ES7 214-1AE30-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1214C DC/DC/DC", "6ES7 214-1AG31-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1214C DC/DC/DC", "6ES7 214-1AG40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1214C DC/DC/Rly", "6ES7 214-1HE30-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1214C DC/DC/Rly", "6ES7 214-1HG31-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1214C DC/DC/Rly", "6ES7 214-1HG40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1215C AC/DC/Rly", "6ES7 215-1BG31-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1215C AC/DC/Rly", "6ES7 215-1BG40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1215C DC/DC/DC", "6ES7 215-1AG31-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1215C DC/DC/DC", "6ES7 215-1AG40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1215C DC/DC/Rly", "6ES7 215-1HG31-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1215C DC/DC/Rly", "6ES7 215-1HG40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1217C DC/DC/DC", "6ES7 217-1AG40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1212FC DC/DC/DC", "6ES7 212-1AF40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1212FC DC/DC/Rly", "6ES7 212-1HF40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1214FC DC/DC/DC", "6ES7 214-1AF40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1214FC DC/DC/Rly", "6ES7 214-1HF40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1215FC DC/DC/DC", "6ES7 215-1AF40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU 1215FC DC/DC/Rly", "6ES7 215-1HF40-0XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU SIPLUS", "6AG1 214-1AG40-2XB0", s71200Versions);
            AddPlcVersions(items, "SIMATIC S7-1200", "CPU SIPLUS RAIL", "6AG1 215-1AG40-4XB0", s71200Versions);

            AddPlcVersions(items, "SIMATIC S7-1500", "CPU 1511-1 PN", "6ES7 511-1AK02-0AB0", s71500Versions);
            AddPlcVersions(items, "SIMATIC S7-1500", "CPU 1511F-1 PN", "6ES7 511-1FK02-0AB0", s71500Versions);
            AddPlcVersions(items, "SIMATIC S7-1500", "CPU 1513-1 PN", "6ES7 513-1AL02-0AB0", s71500Versions);
            AddPlcVersions(items, "SIMATIC S7-1500", "CPU 1513F-1 PN", "6ES7 513-1FL02-0AB0", s71500Versions);
            AddPlcVersions(items, "SIMATIC S7-1500", "CPU 1515-2 PN", "6ES7 515-2AM02-0AB0", s71500Versions);
            AddPlcVersions(items, "SIMATIC S7-1500", "CPU 1515F-2 PN", "6ES7 515-2FM02-0AB0", s71500Versions);
            AddPlcVersions(items, "SIMATIC S7-1500", "CPU 1516-3 PN/DP", "6ES7 516-3AN02-0AB0", s71500Versions);
            AddPlcVersions(items, "SIMATIC S7-1500", "CPU 1516F-3 PN/DP", "6ES7 516-3FN02-0AB0", s71500Versions);
            AddPlcVersions(items, "SIMATIC S7-1500", "CPU 1517-3 PN/DP", "6ES7 517-3AP00-0AB0", s71500Versions);
            AddPlcVersions(items, "SIMATIC S7-1500", "CPU 1517F-3 PN/DP", "6ES7 517-3FP00-0AB0", s71500Versions);
            AddPlcVersions(items, "SIMATIC S7-1500", "CPU 1518-4 PN/DP", "6ES7 518-4AP00-0AB0", s71500Versions);
            AddPlcVersions(items, "SIMATIC S7-1500", "CPU 1518F-4 PN/DP", "6ES7 518-4FP00-0AB0", s71500Versions);

            AddPlcVersions(items, "ET 200SP", "CPU 1510SP-1 PN", "6ES7 510-1DJ01-0AB0", s71500Versions);
            AddPlcVersions(items, "ET 200SP", "CPU 1510SP F-1 PN", "6ES7 510-1SJ01-0AB0", s71500Versions);
            AddPlcVersions(items, "ET 200SP", "CPU 1512SP-1 PN", "6ES7 512-1DK01-0AB0", s71500Versions);
            AddPlcVersions(items, "ET 200SP", "CPU 1512SP F-1 PN", "6ES7 512-1SK01-0AB0", s71500Versions);

            return items;
        }

        private static void AddPlcVersions(List<PlcCatalogItem> items, string family, string displayName, string orderNumber, IEnumerable<string> versions)
        {
            foreach (string version in GetSupportedPlcVersions(orderNumber, versions))
            {
                items.Add(new PlcCatalogItem(family, displayName, orderNumber, version));
            }
        }

        private static IEnumerable<string> GetSupportedPlcVersions(string orderNumber, IEnumerable<string> defaultVersions)
        {
            if (string.IsNullOrWhiteSpace(orderNumber))
            {
                return defaultVersions;
            }

            string normalized = orderNumber.Replace(" ", string.Empty).ToUpperInvariant();
            bool isS71200 = normalized.StartsWith("6ES72", StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith("6AG12", StringComparison.OrdinalIgnoreCase);
            if (!isS71200)
            {
                return defaultVersions;
            }

            if (normalized.IndexOf("-1", StringComparison.OrdinalIgnoreCase) >= 0 &&
                normalized.IndexOf("40-0XB0", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new[] { "V4.5", "V4.4", "V4.3", "V4.2", "V4.1", "V4.0" };
            }

            if (normalized.IndexOf("31-0XB0", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new[] { "V4.2", "V4.1", "V4.0", "V3.0" };
            }

            if (normalized.IndexOf("30-0XB0", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new[] { "V3.0", "V2.2", "V2.1", "V2.0" };
            }

            return defaultVersions;
        }

        private sealed class PlcCatalogItem
        {
            public string Family { get; private set; }
            public string DisplayName { get; private set; }
            public string OrderNumber { get; private set; }
            public string Version { get; private set; }

            public string TypeIdentifier
            {
                get { return "OrderNumber:" + OrderNumber + "/" + Version; }
            }

            public PlcCatalogItem(string family, string displayName, string orderNumber, string version)
            {
                Family = family;
                DisplayName = displayName;
                OrderNumber = orderNumber;
                Version = version;
            }

            public override string ToString()
            {
                return DisplayName + "    " + Version + "    " + OrderNumber;
            }
        }

        private void ShowSettingsDialog()
        {
            using (var dialog = new Form())
            {
                dialog.Text = "设置";
                dialog.Width = 700;
                dialog.Height = 550;
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.Font = Font;

                var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 10, Padding = new Padding(14) };
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

                TextBox apiKey = AddSettingRow(grid, 0, "API Key", settings.ApiKey, true);
                TextBox baseUrl = AddSettingRow(grid, 1, "Base URL", settings.BaseUrl, false);
                TextBox model = AddSettingRow(grid, 2, "模型", settings.Model, false);
                TextBox projectPath = AddFileRow(grid, 3, "AUTO-PLC 默认项目文件", settings.ProjectPath);
                TextBox outputFolder = AddFolderRow(grid, 4, "AUTO-PLC 生成文件夹", settings.OutputFolder);
                TextBox chatFolder = AddFolderRow(grid, 5, "AUTO-PLC 聊天记录文件夹", settings.ChatFolder);
                CheckBox openTiaUi = AddCheckRow(grid, 6, "打开博图界面", settings.StartTiaWithUserInterface);
                TextBox tiaVersion = AddSettingRow(grid, 7, "博图版本", settings.TiaPortalVersion, false);
                TextBox tiaPublicApiDir = AddFolderRow(grid, 8, "Openness PublicAPI", settings.TiaPortalPublicApiDir);

                var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
                var save = new Button { Text = "保存", Width = 90, DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "取消", Width = 90, DialogResult = DialogResult.Cancel };
                buttons.Controls.Add(save);
                buttons.Controls.Add(cancel);
                grid.Controls.Add(buttons, 0, 9);
                grid.SetColumnSpan(buttons, 2);

                dialog.Controls.Add(grid);
                dialog.AcceptButton = save;
                dialog.CancelButton = cancel;

                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    string oldChatFolder = settings.ChatFolder;
                    bool oldOpenTiaUi = settings.StartTiaWithUserInterface;
                    string oldTiaVersion = settings.TiaPortalVersion;
                    string oldTiaPublicApiDir = settings.TiaPortalPublicApiDir;
                    settings.ApiKey = apiKey.Text.Trim();
                    settings.BaseUrl = baseUrl.Text.Trim();
                    settings.Model = model.Text.Trim();
                    settings.ProjectPath = projectPath.Text.Trim();
                    settings.OutputFolder = outputFolder.Text.Trim();
                    settings.ChatFolder = chatFolder.Text.Trim();
                    settings.StartTiaWithUserInterface = openTiaUi.Checked;
                    settings.TiaPortalVersion = AutoPlcSettings.NormalizeTiaPortalVersion(tiaVersion.Text.Trim());
                    settings.TiaPortalPublicApiDir = AutoPlcSettings.NormalizeTiaPortalPublicApiDir(settings.TiaPortalVersion, tiaPublicApiDir.Text.Trim());

                    settings.Save();
                    bool tiaPathChanged =
                        !string.Equals(oldTiaVersion, settings.TiaPortalVersion, StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(oldTiaPublicApiDir, settings.TiaPortalPublicApiDir, StringComparison.OrdinalIgnoreCase);
                    OpennessAssemblyResolver.Configure(settings);
                    if (oldOpenTiaUi != settings.StartTiaWithUserInterface || tiaPathChanged)
                    {
                        TiaAutomationService.ShutdownSharedPortal();
                    }
                    MoveChatDatabaseIfNeeded(oldChatFolder, settings.ChatFolder);
                    chatDatabase = new ChatDatabase(settings.ChatFolder);
                    LoadSessions();
                    UpdateSelectedProjectLabel();
                    chkOpenTiaUi.Checked = settings.StartTiaWithUserInterface;
                    AddAssistantBubble(tiaPathChanged
                        ? "设置已保存。博图 Openness 路径已更新；如果本次运行中已经调用过博图自动化，请重启 AUTO-PLC 后再继续使用。"
                        : "设置已保存。");
                }
            }
        }

        private TextBox AddSettingRow(TableLayoutPanel grid, int row, string label, string value, bool password)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            grid.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, row);
            var textBox = new TextBox { Dock = DockStyle.Fill, Text = value ?? string.Empty, UseSystemPasswordChar = password };
            grid.Controls.Add(textBox, 1, row);
            return textBox;
        }

        private CheckBox AddCheckRow(TableLayoutPanel grid, int row, string label, bool value)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            grid.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, row);
            var checkBox = new CheckBox { Dock = DockStyle.Fill, Checked = value };
            grid.Controls.Add(checkBox, 1, row);
            return checkBox;
        }

        private TextBox AddFolderRow(TableLayoutPanel grid, int row, string label, string value)
        {
            TextBox textBox = AddPathRow(grid, row, label, value);
            Button browse = (Button)((TableLayoutPanel)textBox.Parent).GetControlFromPosition(1, 0);
            browse.Click += (s, e) =>
            {
                using (var dialog = new FolderBrowserDialog())
                {
                    dialog.Description = label;
                    if (!string.IsNullOrWhiteSpace(textBox.Text) && Directory.Exists(textBox.Text))
                    {
                        dialog.SelectedPath = textBox.Text;
                    }

                    if (dialog.ShowDialog(this) == DialogResult.OK)
                    {
                        textBox.Text = dialog.SelectedPath;
                    }
                }
            };

            return textBox;
        }

        private TextBox AddFileRow(TableLayoutPanel grid, int row, string label, string value)
        {
            TextBox textBox = AddPathRow(grid, row, label, value);
            Button browse = (Button)((TableLayoutPanel)textBox.Parent).GetControlFromPosition(1, 0);
            browse.Click += (s, e) =>
            {
                using (var dialog = new OpenFileDialog())
                {
                    dialog.Title = label;
                    dialog.Filter = "TIA Portal project (*.ap17;*.ap16;*.ap15)|*.ap17;*.ap16;*.ap15|All files (*.*)|*.*";
                    if (!string.IsNullOrWhiteSpace(textBox.Text))
                    {
                        string folder = Path.GetDirectoryName(textBox.Text);
                        if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
                        {
                            dialog.InitialDirectory = folder;
                        }
                    }

                    if (dialog.ShowDialog(this) == DialogResult.OK)
                    {
                        textBox.Text = dialog.FileName;
                    }
                }
            };

            return textBox;
        }

        private TextBox AddPathRow(TableLayoutPanel grid, int row, string label, string value)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            grid.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, row);

            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));

            var textBox = new TextBox { Dock = DockStyle.Fill, Text = value ?? string.Empty };
            var browse = new Button { Text = "浏览", Dock = DockStyle.Fill };
            panel.Controls.Add(textBox, 0, 0);
            panel.Controls.Add(browse, 1, 0);
            grid.Controls.Add(panel, 1, row);
            return textBox;
        }

        private void MoveChatDatabaseIfNeeded(string oldFolder, string newFolder)
        {
            if (string.IsNullOrWhiteSpace(oldFolder) || string.IsNullOrWhiteSpace(newFolder))
            {
                return;
            }

            string oldFullPath = Path.GetFullPath(oldFolder);
            string newFullPath = Path.GetFullPath(newFolder);
            if (string.Equals(oldFullPath, newFullPath, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(oldFullPath))
            {
                return;
            }

            Directory.CreateDirectory(newFullPath);
            foreach (string path in Directory.GetFiles(oldFullPath, "*.chatdb"))
            {
                string target = Path.Combine(newFullPath, Path.GetFileName(path));
                if (!File.Exists(target))
                {
                    File.Copy(path, target);
                }
            }
        }
    }
}
