# 小小学习助手｜换电脑与开发交接

这是一个给小学高年级学生用的本地问答网站。孩子可以在手机浏览器中打字、拍照或选图。数学题给答案和步骤，生活问题尽量简短。当前用一个 `ChatAgent` 调度多个工具，模型推理、教材和对话数据都在运行网站的电脑上。

**换开发账号后，项目本身不需要填写 OpenAI API Key。** 网站通过本机 Ollama 调用 Qwen。开发助手登录、Git 仓库访问和网站运行分开处理。换电脑前确认个人账号有权访问并使用仓库。请在新环境单独登录，不要把令牌、登录文件、对话数据库或孩子的照片放进 Git。

## 1. 在新 Windows 电脑上跑起来

安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 和 [Ollama](https://ollama.com/download/windows)。用有权限的账号克隆仓库。以下命令均在包含 [StudyAgent.csproj](StudyAgent.csproj) 的仓库根目录执行。启动 Ollama 后打开 PowerShell。

```powershell
dotnet --list-sdks
ollama pull qwen3-vl:8b-instruct
ollama pull qwen3-embedding:0.6b
ollama list
dotnet build .\StudyAgent.csproj
```

首次拉取模型、还原 NuGet 包需要联网。网页是原生 HTML、CSS 和 JavaScript，无需 npm。网站启动时用 EF Core 自动迁移 SQLite，保留 [迁移文件](History/Migrations)，无需安装数据库服务。新克隆的仓库从空白对话开始。

### 按仓库当前配置启动

[appsettings.json](appsettings.json) 中的 `Mcp.Transport` 是 `StreamableHttp`。在两个 PowerShell 窗口分别运行下面的命令。

**窗口一**先启动计算器，等控制台显示监听 `http://localhost:5100`，保持运行。

```powershell
dotnet run --project .\mcp\CalculatorMcpServer\CalculatorMcpServer.csproj --no-launch-profile
```

**窗口二**再启动网站，浏览器打开 [http://127.0.0.1:5081](http://127.0.0.1:5081)。

```powershell
dotnet run --project .\StudyAgent.csproj --no-launch-profile --urls http://127.0.0.1:5081
```

网站内置 MCP Client，无需启动独立的 [CalculatorMcpClient](mcp/CalculatorMcpClient/Program.cs)。它是单独验证协议的控制台示例。结束时在两个窗口分别按 Ctrl+C。

**想只启动网站**，先停止项目，将根配置的 `Mcp.Transport` 改为 `Stdio`，重新生成后只执行窗口二的命令。网站首次发现工具时自动启动计算器子进程。切换模式要重新生成，避免使用旧的配置副本。

**用 iPhone 测试**时，先按 [README 的局域网步骤](README.md#用-iphone-访问) 让网站监听家庭网络地址。手机上的 localhost 指手机自己。当前全家共用一个用户，网站没有登录保护。只在可信家庭网络开放网站端口，Ollama 和 MCP 继续留在本机。

## 2. 一次提问经过哪些组件

```text
浏览器 wwwroot/app.js → 网站 POST /api/chat → Program.cs
    ├─ ConversationStore 读取对话，MemoryRetriever 读取已生效的偏好
    ├─ ChatAgent.ReplyAsync → Ollama POST /api/chat（127.0.0.1:11434）
    │    ├─ Qwen 返回 tool_calls → ToolRegistry.Resolve → 执行工具
    │    │                         → 追加 role=tool 的结果 → 再问 Qwen
    │    └─ Qwen 给出最终回答 → 结束本次循环
    └─ SaveTurnAsync 保存问答、工具记录和适用的记忆任务 → 返回网页
后台 MemoryExtractionWorker → MemoryProcessor → 提取、校验并保存记忆
```

两个 `/api/chat` 分属网站和 Ollama。浏览器只请求网站。每次提问最多执行 3 轮工具调用，每轮最多 4 个，同一轮按顺序执行。模型可以直接回答，也可以先查教材再计算。

| 模块 | 从哪里读起 | 要点 |
| --- | --- | --- |
| 网页和入口 | [app.js](wwwroot/app.js) · [Program.cs](Program.cs) | 网页提交当前问题、会话 ID 和版本，服务端恢复历史。 |
| Agent 和工具 | [ChatAgent](ChatAgent.cs) · [ToolRegistry](ToolRegistry.cs) | Qwen 看到名称、描述和参数定义。C# 按名称查找并执行委托。`lookup_word` 和 `date_math` 在网站进程内执行。 |
| MCP 计算器 | [注册](McpIntegration/McpRegistration.cs) · [发现与缓存](McpIntegration/McpToolProvider.cs) · [适配器](McpIntegration/CalculatorToolAdapter.cs) | `tools/list` 发现工具，网站只接纳 `calculate`。模型选中后才发 `tools/call`。 |
| 教材检索 | [检索工具](Rag/KnowledgeSearchTool.cs) · [索引](Rag/Indexing/KnowledgeIndex.cs) · [向量检索](Rag/Retrieval/Vector/VectorRetriever.cs) | 调用 `search_knowledge` 时按需切分 [Math.md](Data/Math.md)、生成或复用向量，按余弦相似度取相关小节。原文供模型使用，网页显示命中摘要。 |
| 历史和长期记忆 | [ConversationStore](History/ConversationStore.cs) · [后台提取](Memory/MemoryProcessor.cs) · [读取](Memory/MemoryRetriever.cs) | 网页等待本轮问答保存完成，记忆提取在后台进行。新对话也能使用已生效的偏好。 |

数据保存在 `App_Data/study.db`。对话和工具记录在 `Conversations`、`Messages`，提取任务和记忆在 `MemoryJobs`、`Memories`，教材索引在 `KnowledgeChunks`。原始图片不入库，回答可能包含图片文字。

## 3. Visual Studio 2026 调试

使用两个 VS 窗口，分别打开 [计算器服务项目](mcp/CalculatorMcpServer/CalculatorMcpServer.csproj) 和 [网站项目](StudyAgent.csproj)。与上面的命令行启动方式二选一。HTTP 模式先启动服务，再启动网站。Ctrl+F5 运行，F5 调试。网站使用 [启动配置](Properties/launchSettings.json) 时，HTTP 地址为 [http://localhost:60087](http://localhost:60087)，实际端口看控制台。计算器协议端点由根配置指定为 `http://localhost:5100/mcp`。

在网站新建对话，输入「请调用 calculate 计算 167 × 8 − 36」。按下表顺序观察，F10 执行当前行，F5 继续到下一个断点。

| 断点位置 | 看什么 |
| --- | --- |
| [Program.cs](Program.cs) 中的 `new ChatAgent(...)` | 展开 `mcpTools`，查看 `Name`、`ViaMcp` 和 `McpTransport`。 |
| [ChatAgent.ReplyAsync](ChatAgent.cs) 中的 `var assistant = response.Message` | 展开 `response.Message.ToolCalls`，看 `Function.Name` 和 `Arguments`。没有调用时可直接返回答案。 |
| 同一方法中的 `await tool.ExecuteAsync(...)` | 查看 `tool.Name`。要跟进远程计算，在服务项目的 [Calculate](mcp/CalculatorMcpServer/Tools/CalculatorMcpTools.cs) 也打断点。 |
| 同一方法中的 `toolRuns.Add(...)` | 查看 `result.Output`。下一轮在 `AskModelAsync` 前看 `messages` 末尾的工具结果。 |

**验证 MCP** 时，答案应为 **1300**。确认网页显示「MCP 计算器（Streamable HTTP）」并且服务端日志出现 `tools/call`。只有正确答案无法证明工具被调用。`tools/list` 可能因缓存只出现一次。

**验证 RAG 与计算器协作** 时，另开新对话，避免旧答案影响结果。

> 先用教材检索工具查星芽花园三角形花坛的底、高和花名。保持面积不变，每平方米改种 13 株。请调用计算器算出总株数，找不到原题就告诉我，不要猜。

预期能看到教材命中和 MCP 计算记录。底 18 米、高 7 米，面积 63 平方米，应种 **819 株金盏菊**。模型可能合并算式或分两轮计算。

## 4. 快速排查

| 现象 | 先检查 |
| --- | --- |
| 网站无法连接 Ollama | 确认 Ollama 已启动，`ollama list` 中有配置的模型。`ollama ps` 只显示已加载的模型，首次提问前为空很正常。 |
| 网页显示「本地计算器」 | 连接或发现工具时失败，本轮使用本地备用实现。检查 HTTP 服务是否已启动、端口是否一致，再发起新提问。 |
| 网页显示「MCP 计算器调用失败」 | 已选择 MCP 工具，执行时失败。适配器会把错误交给模型，不会自动改用本地计算器重算。 |
| 没看到教材检索 | 先看 `ToolCalls` 是否包含 `search_knowledge`，再检查 `Rag.Enabled`、向量模型和教材文件。首次建索引可能较慢。 |
| 想把程序错误和模型行为分开排查 | 运行 `dotnet run --project .\tests\AgentChecks.csproj`。现有检查使用模拟模型和临时数据库，不验证真实 Ollama 或 MCP 通信。 |

## 5. 在新会话中继续

可以把下面这段话发给新的开发助手。详细学习笔记见 [README](README.md)。

> 请先读 HANDOFF.md、README.md 和当前 Git 状态。这个项目以本地推理为前提，当前是单 Agent、多工具，保留 STDIO 和 Streamable HTTP。Multi-Agent 只讨论过设计，尚未实现。请用中文简短解释，结合现有 C# 代码一步步讲。没有明确要求时先不改代码，启动、调试、部署和 Git 提交推送由我自己操作。
