# AUTO-PLC

AUTO-PLC 是一个基于 Windows Forms 的 PLC 自动化桌面助手。它把大模型对话、DeepSeek 接口和 Siemens TIA Portal Openness API 连接起来，让用户可以用自然语言完成部分博图工程操作，例如新建 TIA Portal 项目、添加 PLC 设备、生成 SCL 程序、写入变量表、导入并编译程序块。

当前项目目标是减少 PLC 工程创建和 SCL 编写时的重复劳动。用户在界面中输入需求后，程序会先判断这是一条普通对话，还是需要调用本地工具的自动化任务；如果需要操作博图项目，就会通过 TIA Portal Openness 打开或附加到博图实例，并对项目进行修改。

## 主要功能

- 基于 DeepSeek Chat Completions 接口进行对话。
- 自动判断用户意图，并分发到本地 PLC 工具。
- 新建 TIA Portal V17 项目。
- 向已有项目添加 PLC 设备。
- 支持常见 S7-1200、S7-1500、ET 200SP CPU 型号选择。
- 根据自然语言生成 SCL 程序。
- 将 SCL 外部源导入 TIA Portal，并生成/更新 OB、FB、FC、DB。
- 自动编译 PLC 软件，并在失败时最多尝试让模型修正 SCL。
- 自动创建或更新 PLC 变量表。
- 每个对话独立保存，方便按项目或需求回溯。
- 支持设置 API Key、模型、默认项目路径、SCL 输出目录和聊天记录目录。

## 技术栈

- C#
- .NET Framework 4.8
- Windows Forms
- Siemens TIA Portal Openness API
- DeepSeek API
- MSBuild / Visual Studio 2022

## 目录结构

```text
AUTO-PLC/
  AUTO-PLC.sln                 Visual Studio 解决方案
  AUTO-PLC.csproj              C# WinForms 项目文件
  Program.cs                   程序入口
  Form1.cs                     主窗口、对话界面、设置窗口、自动化窗口
  Form1.Designer.cs            WinForms 设计器文件
  DeepSeekClient.cs            DeepSeek API 客户端、SCL 生成和修正提示词
  LocalToolRouter.cs           用户意图识别后的本地工具路由与参数修正
  TiaAutomationService.cs      TIA Portal Openness 自动化实现
  PlcToolFunctions.cs          对外封装的 PLC 工具函数
  AutoPlcSettings.cs           本地配置读写
  ChatDatabase.cs              聊天记录保存和加载
  ChatSession.cs               对话会话模型
  ChatMessage.cs               单条聊天消息模型
  ToolCallDecision.cs          模型工具调用决策结构
  PlcTagDefinition.cs          PLC 变量定义结构
  CompileAttemptResult.cs      SCL 导入和编译结果
  LocalToolResult.cs           本地工具执行结果
  source/                      图标和界面资源
```

根目录下的 `source/12311.pdf` 看起来是项目资料或参考文档，不参与当前 C# 项目编译。

## 环境要求

1. Windows 系统。
2. Visual Studio 2022，或安装包含 C#/.NET Framework 构建工具的 MSBuild。
3. .NET Framework 4.8 Developer Pack。
4. Siemens TIA Portal V17。
5. TIA Portal Openness 已安装并可用。
6. 当前 Windows 用户需要有权限运行 TIA Portal Openness。通常需要把用户加入 Siemens Openness 相关用户组，并重新登录系统。
7. DeepSeek API Key。

项目文件当前引用的 Siemens DLL 路径是：

```text
C:\Program Files\Siemens\Automation\Portal V17\PublicAPI\V17\Siemens.Engineering.dll
```

如果你的 TIA Portal 安装路径或版本不同，需要修改 `AUTO-PLC.csproj` 里的 `HintPath`。

## 构建方式

用 Visual Studio 打开：

```text
AUTO-PLC\AUTO-PLC.sln
```

选择 `Debug` 或 `Release`，平台选择 `Any CPU`，然后生成解决方案。

也可以使用 MSBuild：

```powershell
& 'D:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe' '.\AUTO-PLC\AUTO-PLC.sln' /p:Configuration=Debug /p:Platform='Any CPU' /m
```

Release 构建：

```powershell
& 'D:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe' '.\AUTO-PLC\AUTO-PLC.sln' /p:Configuration=Release /p:Platform='Any CPU' /m
```

构建产物默认在：

```text
AUTO-PLC\bin\Debug\AUTO-PLC.exe
AUTO-PLC\bin\Release\AUTO-PLC.exe
```

## 首次运行

1. 启动 `AUTO-PLC.exe`。
2. 点击左侧 `设置`。
3. 填写 `API Key`。
4. 确认 `Base URL`，默认是：

```text
https://api.deepseek.com
```

5. 确认 `模型`，默认是：

```text
deepseek-v4-pro
```

6. 设置默认 TIA 项目文件、SCL 输出目录和聊天记录目录。
7. 如果希望自动化时显示博图窗口，勾选 `打开博图界面`。

配置会保存到程序运行目录：

```text
AutoPlcSettings.json
```

聊天记录默认保存到：

```text
ChatDatabases\
```

每个对话是一个独立的 `.chatdb` 文件。

## 使用示例

### 新建博图项目

```text
在 D:\PLCProjects 下新建一个名为 DemoLine 的博图 V17 项目
```

### 给项目添加 PLC

可以先点击左侧 `自动化`，选择 CPU 型号，然后复制生成的描述，再发送给助手。CPU 类型标识必须类似：

```text
OrderNumber:6ES7 215-1AG40-0XB0/V4.5
```

示例：

```text
给 D:\PLCProjects\DemoLine\DemoLine.ap17 添加 PLC，PLC 名称 PLC_1，IP 地址 192.168.0.1，CPU 类型标识 OrderNumber:6ES7 215-1AG40-0XB0/V4.5
```

### 生成并写入 SCL 程序

```text
给当前项目写一个 Main OB，启动按钮 %I0.0 控制指示灯 %Q0.0
```

或者：

```text
在 D:\PLCProjects\DemoLine\DemoLine.ap17 中添加一个 FB_Motor，实现启动、停止、自保持和故障复位逻辑
```

程序会生成 SCL 文件，导入到 TIA Portal，生成块，并执行编译。编译失败时会把编译日志交给模型修正，默认最多修正 3 次。

### 创建变量表

```text
添加变量表 IO_Tags，Start Bool %I0.0，Stop Bool %I0.1，Motor Bool %Q0.0
```

## 程序工作流程

1. 用户在 `Form1` 输入消息。
2. `Form1.SendCurrentMessageAsync` 保存用户消息，并构造工具上下文。
3. `LocalToolRouter.TryCreateDirectPlcDecision` 先尝试识别明确的 PLC 添加请求。
4. 如果不能直接识别，`DeepSeekClient.DecideToolAsync` 会让模型输出工具调用 JSON。
5. `LocalToolRouter.ExecuteAsync` 根据 `ToolName` 调用具体本地工具。
6. `TiaAutomationService` 通过 TIA Portal Openness 修改博图项目。
7. 执行结果回写到当前对话，并保存到 `.chatdb`。

