# 小小学习助手

**换电脑或接手开发**，请先看 [项目交接指南](HANDOFF.md)，里面有当前启动顺序、架构图、Visual Studio 断点和验证题。下文按学习阶段记录，部分早期示例使用 STDIO。

一个给小学五年级孩子使用的本地 AI 问答网页。支持多轮文字提问、选择或拍摄图片，并在同一浏览器页面中切换对话。后端使用 ASP.NET Core，通过本机 Ollama 调用 Qwen3-VL 模型。

## 工作原理

```text
iPhone 浏览器 → 家庭 Wi-Fi → ASP.NET Core（电脑）→ Ollama（同一台电脑）→ 本地模型
```

题目和图片由你的电脑本地处理。首次下载模型和还原依赖需要联网。完成的问答和工具记录保存在运行网站的电脑上，刷新后可继续。照片只供当次提问使用，图片中的文字可能出现在已保存的回答里。模型可能看错题或算错，请核对重要答案。

## 第一课：模型如何使用计算器

先在 [ChatAgent.cs](ChatAgent.cs) 找到 `ReplyAsync`。从浏览器看，孩子点一次发送，网页只请求一次 `/api/chat`。在后端，这一次请求可以和模型对话多轮。

1. **告诉模型有什么工具。** 从 5.8 起，网站优先从 MCP Server 获取 `calculate` 的说明和参数，离线测试及回退路径可用 [CalculatorTool.cs](CalculatorTool.cs) 的本地定义。[ChatAgent.cs](ChatAgent.cs) 的 `AskModelAsync` 把注册表中的说明放进发给 Ollama 的 `tools` 数组。模型只接收说明，看不到 C# 源码。
2. **让模型选择。** 模型可以直接返回文字，也可以在 `message.tool_calls` 里请求计算。代码没有根据问题里有没有数字来决定是否调用。模型也可能跳过工具。
3. **执行请求。** C# 检查工具名和参数，[Calculator.cs](Calculator.cs) 只解析四则运算、括号、小数和正负号。算式最多 120 个字符。计算中间值保留分数，最终结果能在 12 位小数内精确表示时用十进制显示，其余显示约分后的分数。
4. **把结果交回模型。** 保留带有工具请求的 `assistant` 消息，然后追加一条 `role: "tool"` 的消息。模型再看一次完整对话，给出讲解或继续调用。最多允许三轮，每轮最多四次工具调用。超限时后端停止本次请求。

例如问“167 × 8 − 36 等于多少？”，模型选择工具时，返回的消息可能是这样：

```json
{
  "role": "assistant",
  "content": "",
  "tool_calls": [
    {
      "function": {
        "name": "calculate",
        "arguments": {
          "expression": "167 * 8 - 36"
        }
      }
    }
  ]
}
```

此时文字内容为空也正常。C# 算出 `1300`，把算式和结果发回模型。网页把计算记录和模型讲解分开展示。后续追问只带最近的文字记录和当次图片。工具调用会增加模型往返次数，图片题可能更慢。单次模型请求的上下文设置为 4096 个 token。

### 不启动网站也能练习

在项目根目录打开 PowerShell，运行下面的离线检查。它使用模拟的 Ollama 回复，无需安装或启动模型。

```powershell
dotnet run --project tests/AgentChecks.csproj
```

看到 `All offline tool and agent checks passed.` 表示离线检查通过。打开 [tests/Program.cs](tests/Program.cs)，找到 `new FakeOllama(calculate, answer)`。这里预设了两次模型回复，第一次请求计算，第二次给出答案。中间实际执行 C# 计算。想看具体过程，可以把 `tests/AgentChecks.csproj` 作为调试项目，在下列位置依次打断点。

- `ChatAgent.ReplyAsync` 中的 `if (assistant.ToolCalls ...)`，看模型选了什么。
- `CalculatorTool.Execute` 中的 `Calculator.Calculate(expression)`，看实际算式。
- `ChatAgent.ReplyAsync` 中的 `return new ChatReply(...)`，看 `messages` 中追加的工具结果和最终回答。

协议细节可查阅 [Ollama 工具调用文档](https://docs.ollama.com/capabilities/tool-calling)。

### 在已装好环境的电脑上手动体验

1. 从开始菜单打开 Ollama，在 PowerShell 用 `ollama list` 确认有 `qwen3-vl:8b-instruct`。如果命令不在 PATH，可使用 `C:\AIStudy\Ollama\ollama.exe list`。如果上个版本的网页还在运行，先在它的运行窗口中用 Ctrl+C 停止旧版，或换一个空闲端口。
2. 打开项目目录，用下面的命令启动仅本机可访问的网页。

   ```powershell
   Set-Location C:\AIStudy\StudyAgent20261221
   dotnet run --project StudyAgent.csproj --urls http://127.0.0.1:5081
   ```

3. 浏览器打开 [本机学习助手](http://127.0.0.1:5081)，分别新建对话，试试“167 × 8 − 36 等于多少？”和“为什么天空是蓝色的？”。观察回答上方是否有“MCP 计算器”或“本地计算器”记录。也可以用浏览器开发者工具查看 `/api/chat` 返回的 `calculations` 数组。数组为空表示该次回答没执行计算器。
4. 如果数学题没有调用工具，试试明确要求“请使用计算器计算 167 × 8 − 36”。仍无记录时，先检查是否运行了新版，再看 Ollama 返回的 `message.tool_calls`。如果模型只生成了看起来像工具调用的普通文字，后端不会执行它。拍照时要对照原题核对算式，模型可能误读图片或在解释时抄错结果。
5. 测试结束后，在启动网页的 PowerShell 中按 Ctrl+C。下面的局域网启动方式留给需要手机访问时使用。

## 第二课：一次提问如何使用多个工具

[ToolRegistry.cs](ToolRegistry.cs) 中的 `AgentTool` 把名称、描述、参数格式和 C# 方法关联起来。`Definition` 只包含模型能看到的说明。`ExecuteAsync` 的类型是 `Func<JsonElement, CancellationToken, Task<ToolResult>>`。原有三个同步工具继续使用 `Func<JsonElement, object>`，由构造函数用 `Task.FromResult` 包装结果。第四个工具需要等待本地模型和数据库，直接使用异步委托。

| 工具名 | 参数示例 | 结果 |
| --- | --- | --- |
| `calculate` | `{"expression":"6*7"}` | 算式和结果 42 |
| `lookup_word` | `{"word":"curious"}` | 词性、中文释义和英文例句 |
| `search_knowledge` | `{"query":"星芽花园 三角形花坛 种花"}` | 4.7.4 新增。启用 RAG 时可查本地数学讲义 |
| `date_math` | `{"date":"today"}` | 运行后端的电脑的本地日期、中英文星期 |
| `date_math` | `{"date":"2028-02-28","days":1}` | 2028-02-29，星期二，Tuesday。负数表示往前推 |
| `date_math` | `{"date":"2028-02-28","endDate":"2028-03-01"}` | 相隔 2 个自然日。结束减起始，反过来是 -2，同一天是 0 |

日期使用公历，不排除周末或节假日。`days` 和 `endDate` 二选一，也可以都省略。[DictionaryTool.cs](DictionaryTool.cs) 首次查词时从 [Data/EnglishWords.json](Data/EnglishWords.json) 读取 216 个基础词条。忽略大小写和首尾空格，按单词原形匹配。没有收录的单词会返回提示。要扩充词库，照已有格式添加小写键、`meaning` 和 `example`，重新构建并重启即可。

### 跟着一次请求打断点

1. 在 [ChatAgent.cs](ChatAgent.cs) 的 `AskModelAsync` 查看 `tools`。`Rag.Enabled` 为 `true` 时有四个工具，关闭时只有计算器、词典和日期工具。
2. 在 `var tool = registry.Resolve(call.Function.Name);` 暂停。观察 `round`、`calls.Length`、`call.Id`、`call.Function.Name` 和 `call.Function.Arguments`。按 F10，检查 `tool.Name`。未注册的名称会被拒绝。
3. 在 `var result = await tool.ExecuteAsync(...);` 按 F11 进入工具。`result.Output` 给网页和历史记录，`result.ModelContent` 可单独指定交给模型的内容。参数错误也会反馈给模型。
4. 在下一轮 `AskModelAsync` 之前展开 `messages`。一次模型回复只追加一条 `assistant` 消息，每个请求分别追加一条 `tool` 消息。检查每条消息的 `ToolName` 和 `ToolCallId`。如果模型没有提供 ID，仍按原顺序回传。
5. 最后在 `return new ChatReply(...)` 查看 `toolRuns`。网页用这个数组显示执行记录，轮次从 1 开始，代码里的 `round` 从 0 开始。原来的 `calculations` 只保留计算器记录。

### 两个值得比较的实验

- **同一轮有两个独立请求。** 问“请查词典里的 apple，再用计算器算 6 × 7”。如果模型一次发出两项请求，`calls.Length` 为 2，C# 在同一轮按顺序执行。后端获得两个结果后再询问模型。
- **后一次调用依赖前一次结果。** 问“请先用日期工具算出 2028 年 2 月 28 日的第二天是星期几，再用英语词典查这个星期名称的例句”。理想情况下，第一轮得到 Tuesday，第二轮传入 `{"word":"Tuesday"}`，最后模型给出解释。

真实模型可能合并、拆分或跳过工具调用。以断点和网页实际记录为准。想稳定复现上面两条路径，可以看 [tests/Program.cs](tests/Program.cs) 里的 `mixed` 和 `chained`。它们预设模型的决定，调用真实的本地工具并检查传回的 JSON。

## 第三课 3.1　让对话跨重启保存

第一步先保存历史。点击“新建对话”只创建页面草稿，第一组问答成功后才出现在侧栏。再次打开网站会载入最近更新的对话，也可以选择其他历史继续追问。历史记录保留完整问答，3.2 的记忆提取只保留少量学习信息。

### 从数据到模型

1. [StudyDbContext.cs](History/StudyDbContext.cs) 定义三张表。`Users` 里预置一个用户，`Conversations.UserId` 表示对话归属，`Messages.ConversationId` 表示消息归属。`Position` 决定问答顺序，每组问答令 `Version` 增加 1。
2. [Program.cs](Program.cs) 用 `AddDbContext` 注册 EF Core，启动时用 `MigrateAsync` 应用 [迁移](History/Migrations)。首次启动自动创建项目内容根目录下的 `App_Data/study.db`，无需安装 SQLite 服务或手动建表。以同一目录重启即可继续使用。
3. [app.js](wwwroot/app.js) 用 `GET /api/conversations` 加载侧栏摘要，点击后用 `GET /api/conversations/{id}` 读取完整历史。网页发送 `POST /api/chat` 时只提交当前问题。历史由后端读取。

   ```json
   {
     "conversationId": null,
     "version": 0,
     "messages": [
       {
         "role": "user",
         "content": "我有 7 个苹果。",
         "image": null
       }
     ]
   }
   ```

4. 追问时使用上次响应的 `conversation.id` 和 `conversation.version`。只有旧客户端同时省略这两个字段时才走原来的无状态接口，不写入历史。
5. [ConversationStore.cs](History/ConversationStore.cs) 的 `BuildContextAsync` 只取当前对话最近 9 条文字，加当前问题交给原来的 `ChatAgent.ReplyAsync`。模型返回后，`SaveTurnAsync` 在同一事务中更新对话、写入问题和回答。两次 `SaveChangesAsync` 分别检查版本和写入消息，直到 `CommitAsync` 才一起生效。模型失败时问题会回到输入框。如果网络中断，请先刷新列表确认是否已经保存。
6. 在另一台设备上修改了同一段对话时，旧页面可能收到 HTTP 409。点“刷新列表”加载新版本后再发送。删除当前对话需确认，并通过 `DELETE /api/conversations/{id}?version=...` 一起删除对应消息。

### 在 Visual Studio 中自己验证

- 在 `Program.cs` 调用 `BuildContextAsync` 和 `SaveTurnAsync` 的位置打断点。在 `ConversationStore.cs` 的 `CommitAsync` 再打一个断点。
- 用 F5 启动，新建对话问“请算 3 + 4”。第一次检查 `request.Version` 为 0，`history.Count` 为 1。提交后检查 `saved.Id` 和 `saved.Version`。
- 用 Ctrl+F5 刷新浏览器页面，或者用 Shift+F5 停止调试再按 F5 启动。打开原对话追问“刚才的结果再加 5 呢？”。在调用模型之前展开 `history`，应看到之前的问题、回答和本次追问，`Count` 为 3。新建另一段对话，第一次提问应只看到 1 条。
- 不需要启动网站也能运行 `dotnet run --project tests/AgentChecks.csproj`。[历史测试](tests/HistoryChecks.cs) 使用独立的临时 SQLite 文件，关闭连接后重新打开，验证恢复、消息顺序、上下文限制、版本冲突和级联删除。

### 数据范围

当前只有一个共享档案，没有登录。能访问网站的设备都能查看和删除同一份对话。仅本机测试时用 localhost。数据库未加密，保存在网站目录的 `App_Data`，不在 `wwwroot` 内。该目录已排除在 Git 和项目发布内容之外。换机只拉取代码不会带走历史记录。需要搬迁时先停止网站，备份整个 `App_Data` 目录，再转移到新电脑相同位置，避免覆盖当地已有记录。

## 第三课 3.2　用 BackgroundService 在后台提取记忆

先试一句“我最喜欢英语。我读五年级。以后请分步骤回答。”这条消息有两种用途。前台为孩子生成回答，后台单独分析这段文字里有什么值得记住。

```text
网页请求 → ChatAgent 回答 → 保存问答和待办任务 → 提交事务 → 返回网页
                                      ↓ 提交后后台就能看到任务
后台服务 → 取一条到期任务 → 本地模型提取候选 → C# 校验 → 保存记忆并完成任务
```

### 顺着代码理解两次模型请求

1. [ConversationStore.SaveTurnAsync](History/ConversationStore.cs) 把用户消息关联到一条 `MemoryJobs` 记录。EF Core 自动填充 `SourceMessageId`。网页等到问答和任务一起提交即可。此时后台可以开始工作，前台无需等待提取完成。
2. [Program.cs](Program.cs) 的 `AddHostedService` 注册了 [MemoryExtractionWorker](Memory/MemoryExtractionWorker.cs)。网站启动后它每次等待 5 秒，再尝试处理一条任务。服务的生命周期比请求长，所以每次用 `CreateAsyncScope()` 取得独立的处理器和 DbContext。关闭网页不会取消已入队的任务，停止网站会取消后台工作，未完成的任务留到下次启动。
3. [MemoryExtractor.ExtractAsync](Memory/MemoryExtractor.cs) 单独请求本机 Ollama 的 `/api/chat`。只发送提取指令和这一条用户文字，不附加图片、历史、助手回复或工具。这里用 `format` 指定 [Ollama 结构化输出](https://docs.ollama.com/capabilities/structured-outputs) 的 JSON Schema。先读取 HTTP 返回的 `message.content`，再把其中的 JSON 字符串反序列化为候选数组。
4. [MemoryPolicy.Classify](Memory/MemoryPolicy.cs) 检查候选的证据能否在原话中找到，再限制可保存的值和状态。模型可能漏掉信息或理解错误，原文匹配也无法完全判断语义。记忆表只存规范值和来源 ID 等字段。姓名、联系方式和地址不属于可保存的记忆类型。原始对话仍按 3.1 保存在本机。
5. [MemoryProcessor](Memory/MemoryProcessor.cs) 等模型返回后再开启写事务。来源已删除就丢弃结果。按用户、类型和状态更新记忆，旧任务重试不能覆盖更新的偏好。删除对话会连带删除引用其中消息的任务和记忆。后续修改偏好会把来源改到新消息，删除新来源不会自动恢复旧偏好。

| 原话 | Key | Value | 处理方式 |
| --- | --- | --- | --- |
| 我最喜欢英语。 | FavoriteSubject | 英语 | Active，可供以后检索 |
| 我读五年级。 | Grade | 五年级 | PendingReview，等待家长确认 |
| 以后请分步骤回答。 | AnswerStyle | 分步骤 | Active，可供以后检索 |
| 167 × 8 − 36 等于多少？ | — | — | 预期没有记忆，任务仍可完成 |

### 在 Visual Studio 中观察

1. 在 `SaveTurnAsync` 的 `db.MemoryJobs.Add(...)` 处打断点。发送上面的例句，检查 `source.Content`。继续执行到 `CommitAsync` 时就能看到 EF 分配的 `source.Id`。
2. 在 `MemoryProcessor.ProcessNextAsync` 调用 `extractor.ExtractAsync(...)` 的那一行打断点。继续运行，等后台取到任务，核对 `source.SourceMessageId`。这里已经离开原来的 HTTP 请求。若之前积压了任务，可能先看到别的消息。
3. 在 `MemoryExtractor` 的 `JsonSerializer.Deserialize` 处看 `content`。在 `MemoryProcessor` 的 `MemoryPolicy.Classify` 处用 F10 单步执行，查看 `candidate` 和返回的 `status`。若数组为空，循环体不会命中。可在 `job.Status = JobStatus.Completed` 处看 `candidates.Length`。
4. 如有 SQLite 查看工具，事务提交后可以打开项目下的 `App_Data/study.db` 执行以下只读查询。没有查看工具也可以直接用上面的断点。

```sql
SELECT SourceMessageId, Status, Attempts, NextAttemptUtc
FROM MemoryJobs ORDER BY SourceMessageId DESC LIMIT 10;

SELECT UserId, Key, Value, Status, SourceMessageId
FROM Memories ORDER BY UpdatedAtUtc DESC;
```

模型请求失败或结果格式错误时，任务会分别延迟 30 秒、120 秒重试，第三次仍失败则标记为 `Failed`。空数组是正常结果。`Completed` 表示处理完成，不保证产生记忆。

默认开启，只处理新保存的问答，跳过只有图片和网页默认提示语的消息。不会追溯扫描以前的历史。后台与聊天共享本机模型，连续追问时可能变慢。将 [appsettings.json](appsettings.json) 的 `MemoryExtraction.Enabled` 改为 `false` 后重启，可暂停后台处理并停止新建任务。已有数据保留，重新开启后继续处理待办。

3.2 负责提取和保存，3.3 负责读取和使用。后续“我的记忆”页面将负责审核和管理。可用 [离线测试](tests/MemoryChecks.cs) 观察模拟提取、重试和删除逻辑。

## 第三课 3.3　Memory Retrieval 和 Context Injection

**记忆检索**是在回答前，从 `Memories` 表取出当前用户已生效的学习信息。**上下文注入**是把这些信息写进本次发给模型的 `system` 消息。两步都在 C# 中完成，无需额外调用模型，也不改变模型权重。

```text
当前对话 ID → BuildContextAsync → 最近 9 条文字 + 当前问题 ───────┐
                                                              ↓
当前用户 ID → RetrieveAsync     → 学习偏好 → BuildSystemPrompt → ChatAgent → Ollama
```

### 从代码看一次提问

1. [Program.cs](Program.cs) 先确认对话归属，再用 `conversation.UserId` 调用 [MemoryRetriever.RetrieveAsync](Memory/MemoryRetriever.cs)。对话 ID 会随新建对话改变，同一用户的 ID 保持不变。旧版无状态请求不读取个人记忆。
2. 检索只取 `Status == Active` 的 `Key` 和 `Value`。当前只有三个允许的类别，每类至多一条生效记录，因此每次都读取这几项，暂时无需向量检索。读写共用 [MemoryPolicy.IsAllowedValue](Memory/MemoryPolicy.cs) 校验取值，防止任意文本进入系统提示词。
3. [ChatAgent.BuildSystemPrompt](ChatAgent.cs) 把学科、回答偏好和已确认的年级转成中文，追加到原有指令中。没有可用记忆时直接返回原始指令。提示词要求模型优先参考用户本次明确表达的偏好，缺乏依据时别猜。
4. `ReplyAsync` 在工具循环外构造一次 `messages`。每轮调用模型都带上同一份系统提示词。保存时仍然只写入用户提问和助手回答，不会多出一条系统聊天记录。模型的自然语言回答本身可能提到偏好。

### 在 Visual Studio 验证跨对话记忆

1. 在对话 A 输入“我最喜欢英语。我读五年级。以后请分步骤回答。”等待 3.2 的后台任务提交，并确认提取结果。以没有其他记忆的档案为例，预期学科和回答偏好为 `Active`，年级为 `PendingReview`。模型可能漏提取，任务完成也可能没有产生记忆。
2. 保留 A，**新建对话 B**，问“我最喜欢哪一科？我是几年级？”在同一对话中提问时，历史原文也可能给出答案，难以验证信息来源。
3. 在 `Program.cs` 的 `var reply = await agent.ReplyAsync(history, memories, cancellationToken);` 打断点。检查 `history.Count` 是否为 1，再展开 `memories` 确认只有已生效的条目。
4. 在 `ChatAgent.cs` 的 `var systemPrompt = BuildSystemPrompt(memories);` 处按 F11 查看拼接过程。到 `await AskModelAsync(messages, registry.Definitions, cancellationToken)` 时检查 `messages[0].Content`。上述示例应包含“喜欢的学科：英语”和“回答偏好：分步骤”，不包含“所在年级：五年级”。`messages[1]` 是本次提问。这里可以验证程序送给模型的内容，模型回答是否准确要另外观察。
5. 要做对照实验，可将 [appsettings.json](appsettings.json) 的 `MemoryRetrieval.Enabled` 改为 `false` 后重启，另建对话问同样的问题，检查系统提示词。改回 `true` 后重启即可恢复。这个开关控制读取，`MemoryExtraction.Enabled` 单独控制后台提取和任务创建。两个开关均不删除已有数据。

当前设备共用同一个用户档案，同一网站的不同访问者也会共用这些学习偏好。删除记忆的来源对话后，下一次检索不再读取对应记录。当前对话已有的文字仍按 3.1 的上下文规则发送。

离线验证见 [MemoryChecks.VerifyRetrievalAsync](tests/MemoryChecks.cs)。测试检查发送给模拟 Ollama 的实际 JSON、跨用户隔离、工具多轮调用、待审核和非法取值过滤，以及删除后的重新检索。

## 第四课 4.2.1　从三维向量到本地中文 Embedding

用苹果和香蕉的三维教学向量，手算一次 [VectorMath.CosineSimilarity](Rag/Retrieval/Vector/VectorMath.cs)。下表展示每一步的点积和平方和。

| i | a[i] | b[i] | 点积累加 | A 的平方和 | B 的平方和 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 0 | 0.9 | 0.8 | 0.72 | 0.81 | 0.64 |
| 1 | 0.8 | 0.9 | 1.44 | 1.45 | 1.45 |
| 2 | 0.1 | 0.1 | 1.45 | 1.46 | 1.46 |

两个向量的长度都等于 √1.46，所以余弦相似度为 1.45 ÷ 1.46 ≈ 0.9932。

在实际教材检索中，[LocalEmbedder.cs](Rag/Retrieval/Vector/LocalEmbedder.cs) 调用本机 Ollama 的 `/api/embed` 生成向量。[VectorRetriever.cs](Rag/Retrieval/Vector/VectorRetriever.cs) 用相同的公式比较检索词和教材小节，计算时使用全部维度。

## 第四课 4.5　Basic RAG：用一本数学讲义回答问题

讲义保存在 [Data/Math.md](Data/Math.md)，向量索引保存在 `App_Data/study.db`。沿用本机 Ollama、Qwen3-VL 和 Qwen3-Embedding。4.5 版每次提问前自动检索，当前 4.7.4 版保留同一套检索算法，改由模型在 Agent Loop 中按需调用。

先想一个问题。“三角形面积怎么算？”单靠模型自己的知识也可能答对。换成下面这个问题，才能看到检索的作用。

> 按讲义，星芽花园的三角形花坛种的是什么花？一共多少株？请列出两步计算。

在 [Data/Math.md](Data/Math.md) 中，例题写的是金盏菊，18 × 7 ÷ 2 = 63 平方米，63 × 4 = 252 株。提问里没有这些数字。先观察程序有没有取到这段原文，再看模型有没有用对条件。

### 两条数据流

```text
教材 → 按 ## 分节 → 每节的标题和正文 → /api/embed → SQLite KnowledgeChunks
                                                          ↓
工具参数 query → /api/embed → 查询向量 ─────────────→ 逐条计算余弦相似度
                                                          ↓
命中小节的标题和正文 → role=tool → /api/chat → 回答或调用其他工具
```

1. **切分**　[MarkdownChunker.Split](Rag/Indexing/MarkdownChunker.cs) 只处理约定格式。第一个二级标题前是书名或前言，每个以 `## ` 开头的标题及其后面的正文组成一块。题干、条件和解答放在同一节，空行不会切断内容。标题 1～60 个字符，正文 1～400 个字符。长度按 C# 字符串长度计算，不是 Token 数。超过限制请手工分节，这个小例子不解析复杂 Markdown。
2. **建立索引**　[KnowledgeIndex.LoadAsync](Rag/Indexing/KnowledgeIndex.cs) 在首次调用检索工具时按需建库。程序先把检索词向量化以取得实际维度，然后批量向量化教材。每行保存文件名、小节序号、标题、正文、模型名和 JSON 数组。先完成模型推理，再用独立 DbContext 和短事务替换索引。网站启动时的 EF 迁移只建表。
3. **复用索引**　每次执行检索都会生成新的查询向量。对于这本小讲义，程序每次读取文件，检查小节内容、顺序、模型名和向量维度。全部匹配就复用 SQLite 中的向量。修改标题、正文或模型名后，下次教材检索重新生成整本讲义的向量。若替换了同名同维度的模型权重，建议使用新的模型标签，程序无法从名称和维度判断权重是否变化。
4. **检索**　[VectorRetriever.Rank](Rag/Retrieval/Vector/VectorRetriever.cs) 使用 4.2.1 的 `VectorMath.CosineSimilarity` 逐一打分，过滤低于 `MinSimilarity` 的向量结果，按分数降序排列。[KnowledgeRetriever](Rag/KnowledgeRetriever.cs) 在最后截取 `TopK`。SQLite 负责持久化，C# 做精确扫描。它只适用于本例这样的小教材。
5. **生成**　[ChatAgent.ReplyAsync](ChatAgent.cs) 将检索工具返回的原文以 `tool` 消息追加到对话。后续轮次可以继续参考这些原文，向量始终留在本地检索层。

### 检索策略和执行顺序

网站和离线测试都调用 [AddTextbookRag](Rag/RagServiceCollectionExtensions.cs)。当前只注册向量策略。图中的可选阶段默认跳过。

```text
ChatAgent → ToolRegistry → KnowledgeSearchTool
  └─ KnowledgeRetriever
       ├─ IRetriever（依赖注入容器提供所有已注册的策略）
       │    ├─ VectorRetriever → LocalEmbedder + KnowledgeIndex + VectorMath
       │    └─ KeywordRetriever（预留，未实现）
       ├─ IRankFusion（多路检索时才需要）
       ├─ IReranker（可选，当前未注册）
       └─ TopK → KnowledgeSearchTool → tool 消息
```

1. **检索策略**　每个 [IRetriever](Rag/Retrieval/IRetriever.cs) 接收同一个问题，返回自己排好序的 [KnowledgeHit](Rag/KnowledgeHit.cs) 列表。余弦阈值仅用于向量检索。每条命中携带来源和小节序号，便于识别同一版教材里的同一小节。
2. **排名融合**　增加[关键词检索](Rag/Retrieval/Keyword/README.md)时，同时注册 [IRankFusion](Rag/RankFusion/IRankFusion.cs)。它接收多份排名，可以按小节去重、用 RRF 合并。只注册一路时跳过融合。
3. **重排序和截取**　注册 [IReranker](Rag/Reranking/IReranker.cs) 后，它会收到问题和候选原文。最终按返回顺序取 `TopK`。这样即使星芽花园初排第四，也有机会在重排后进入前三。

在 [RagChecks.VerifyRankingStagesAsync](tests/RagChecks.cs) 中，模拟向量经过实际余弦计算得到初排。关键词、融合和重排使用测试替身，验证调用顺序和候选范围。网站暂未引入 BM25、RRF 或重排序模型。

## 第四课 4.7.4　Agentic RAG 按需检索

第一次调用 Qwen 时，系统提示词包含工具使用规则和学习偏好，教材原文尚未加入。模型可以直接答题、调用其他工具，或返回下列请求。

```json
{
  "function": {
    "name": "search_knowledge",
    "arguments": {
      "query": "星芽花园 三角形花坛 每平方米"
    }
  }
}
```

[KnowledgeSearchTool](Rag/KnowledgeSearchTool.cs) 只接受一个长度为 1～200 的非空字符串 `query`。它复用 [KnowledgeRetriever](Rag/KnowledgeRetriever.cs)，模型不能指定文件、SQL 或模型地址。模型可结合对话选词，不额外调用一次模型做问题改写。拍照时也由模型决定是否从图中提取文字作为检索词。

### 从页面观察三种决定

每个问题都新建一个对话，观察回答上方的工具记录。以下是预期路径，真实模型可能会选不同的工具。

| 输入 | 观察重点 |
| --- | --- |
| 你好！ | 直接回复，无教材检索记录 |
| 167 × 8 − 36 等于多少？ | 可只用计算器，结果 1300 |
| 按数学讲义，星芽花园的花坛如果每平方米改种 6 株，一共多少株？请查讲义并用计算器验证。 | 先查教材，再用 18 × 7 ÷ 2 × 6 得到 378 株。检查是否沿用了讲义里的旧答案 252 株 |

[ToolRegistry](ToolRegistry.cs) 在每次提问时创建一次。一次提问最多执行两次有效检索，可换词重试。重复检索词会返回提示并复用上下文中已有的结果。无命中或本地向量服务不可用时，工具提示资料不足。原有的三轮工具上限仍然生效。

### 断点与观察方法

| 断点 | 观察什么 |
| --- | --- |
| [VectorRetriever.cs](Rag/Retrieval/Vector/VectorRetriever.cs) 的 `await index.LoadAsync(...)` | `query[0].Length` 是实际问题向量的维度。`question` 是模型提交的检索词 |
| [KnowledgeIndex.cs](Rag/Indexing/KnowledgeIndex.cs) 的 `if (cached != null)` | 第一次 `sections.Count` 为 6，空库下 `stored.Count` 为 0。第二次看是否直接返回缓存 |
| [VectorRetriever.cs](Rag/Retrieval/Vector/VectorRetriever.cs) 的 `return scored` | 此时可看到全部小节的 `Score`，比较“星芽花园”和“春游租车” |
| [ChatAgent.cs](ChatAgent.cs) 的 `await AskModelAsync(...)` | 比较首次和下一轮 `messages`。可在 `tool` 消息中看到小节标题和正文，`ToolCallId` 对应模型请求中的 ID |

在浏览器 Network 中查看 `POST /api/chat` 的 `toolRuns`。查找 `name` 为 `search_knowledge` 的记录，`output.query` 是检索词，`output.sections` 包含来源、小节标题和分数。`retrievedSections` 按调用顺序汇总命中，不能据此判断模型实际引用了哪些小节。SQLite 的工具记录保存摘要，检索工具回传的整段原文不额外写入对话历史。模型生成的答案仍可能引用原文。

**对照实验**　把 [appsettings.json](appsettings.json) 中的 `Rag.Enabled` 改为 `false`，重启并新建对话提问，再改回 `true` 重启并新建对话重复提问。每次用新对话，避免上次答案泄露题目条件。也可以只改讲义第二节，把每平方米 4 株改为 5 株，同步把算式和答案改为 315 株，观察下一次查询如何重建索引。

**限制**　默认 `TopK = 3`，本例限制为 1～3，以给 4096 Token 的上下文留空间，长历史和图片仍可能占满窗口。`MinSimilarity = 0.5` 是初始实验值，不是正确率。若没找到例题，可先看 `scored` 再调阈值。未调用检索工具时不会请求向量模型。缺少讲义或向量模型不可用时，检索记录警告，普通聊天仍可使用。新建对话可问一个讲义没有的例子，观察模型能否承认资料不足。

[RagChecks.cs](tests/RagChecks.cs) 提供独立的模拟响应和内存 SQLite 检查。可选运行 `dotnet run --project tests/AgentChecks.csproj`，不需要真实模型。

## 第五课 5.6　用 STDIO 提供计算器 MCP Server

网站和 MCP Server 各有一个入口，共用根目录的 `Calculator.cs`。下图是 5.6 时的结构。5.8 起网站默认通过 MCP 调用计算器，保留进程内计算作为备用。

```text
网站 → CalculatorTool → Calculator.Calculate
MCP 客户端 → STDIO → CalculatorMcpTools.Calculate → Calculator.Calculate
```

1. 打开 [CalculatorMcpServer.csproj](mcp/CalculatorMcpServer/CalculatorMcpServer.csproj)。这是独立的 .NET 10 项目，用 `Compile Include` 链接同一份计算器源码。5.10.4 起同一项目支持 STDIO 和 HTTP。做 5.6～5.8 的 STDIO 实验前，先把根目录 [appsettings.json](appsettings.json) 的 `Mcp.Transport` 设为 `Stdio` 并重新生成。
2. 打开 [StdioServer.cs](mcp/CalculatorMcpServer/Transport/StdioServer.cs) 和 [ServerCapabilities.cs](mcp/CalculatorMcpServer/ServerCapabilities.cs)。`AddMcpServer()` 注册官方 SDK，`WithStdioServerTransport()` 从 stdin 读请求、向 stdout 写响应，`WithToolsFromAssembly()` 在当前程序集中查找工具。日志写到 stderr，避免普通文字混进协议消息。
3. 打开 [CalculatorMcpTools.cs](mcp/CalculatorMcpServer/Tools/CalculatorMcpTools.cs)。`[McpServerToolType]` 标出工具类，`[McpServerTool]` 指定公开名称 `calculate`。SDK 根据方法签名和特性生成参数描述。计算器仍会检查实际输入。无效算式或除零会转为 `McpException`，客户端可以据此提示用户或修正参数。

在仓库根目录用 PowerShell 编译服务端。

```powershell
dotnet build .\mcp\CalculatorMcpServer\CalculatorMcpServer.csproj -c Release
```

正常使用时，由 MCP 客户端启动子进程并接管标准输入和输出。无需预先启动网站、Ollama 或另开窗口运行 Server。客户端使用以下启动参数，换电脑后请调整 DLL 的绝对路径。

- 命令为 `dotnet`。
- 唯一参数为 `C:\AIStudy\StudyAgent20261221\mcp\CalculatorMcpServer\bin\Release\net10.0\CalculatorMcpServer.dll`。

若只想观察启动，可以在 Visual Studio 单独打开服务端项目并按 F5。它会等待协议消息，不会打开网页。直接键入算式无法触发工具。要观察实际调用，可在客户端启动子进程后，将调试器附加到该进程，在 `return Calculator.Calculate(expression);` 打断点。

客户端初始化后，`tools/list` 应列出 `calculate`，必填参数 `expression` 是长度 1 到 120 的字符串。调用 `tools/call` 时，下面的 JSON 是请求中的 `params` 部分。

```json
{
  "name": "calculate",
  "arguments": {
    "expression": "167 * 8 - 36"
  }
}
```

预期返回文本 `1300`。把算式换成 `1 / 0`，预期得到工具错误和“除数不能为零。”的提示。

## 第五课 5.7　用 MCP Client 发现并调用计算器

[CalculatorMcpClient](mcp/CalculatorMcpClient/CalculatorMcpClient.csproj) 是独立的 .NET 10 控制台项目，使用官方 `ModelContextProtocol.Core`。本节由 C# 按名称选择工具。无需启动网站或 Ollama。

```text
CalculatorMcpClient                         CalculatorMcpServer
  McpClient.CreateAsync(transport) ────────→ 启动子进程并建立连接
  client.ListToolsAsync() ── tools/list ──→ 返回工具名称、描述、输入 Schema
  client.CallToolAsync(...) ─ tools/call ─→ CalculatorMcpTools.Calculate
  result.Content          ←──────────────── 返回文本结果或工具错误
```

**STDIO 模式只启动 Client 即可。** [共用构建规则](mcp/CalculatorClient.targets) 中的 `ReferenceOutputAssembly="false"` 让构建系统先生成 Server，同时保持客户端不能直接引用服务端类型。构建完成后，`CopyCalculatorServer` 将服务端文件复制到客户端输出目录下的 `server` 子目录。[McpServerRegistration.cs](mcp/Client/McpServerRegistration.cs) 用 `AppContext.BaseDirectory` 定位 DLL，所以不依赖当前工作目录。

### 用 Visual Studio 调试

打开 `mcp/CalculatorMcpClient/CalculatorMcpClient.csproj`，选择 Debug。第一个断点在 [McpClientFactory.cs](mcp/Client/McpClientFactory.cs)，后两个在客户端 [Program.cs](mcp/CalculatorMcpClient/Program.cs)。按 F5 启动，按 F10 执行当前行后再看返回值。

| 断点位置 | 观察内容 |
| --- | --- |
| `McpClient.CreateAsync(transport, …)` | 查看 `transport` 和 `server.StdioAssembly`。STDIO 模式下 SDK 使用 `dotnet` 和这个 DLL 路径启动子进程，接管它的标准输入和输出。 |
| `client.ListToolsAsync()` | 执行后展开 `tools[0]`，查看 `Name`、`Description` 和 `ProtocolTool.InputSchema`。 |
| `client.CallToolAsync(calculator.Name, arguments)` | 调用前查看 `calculator.Name` 与 `arguments["expression"]`。执行后查看 `result.IsError` 和 `result.Content`。 |

默认算式为 `167 * 8 - 36`，预期发现 `calculate` 并输出 `167 * 8 - 36 = 1300`。想同时观察服务端时，在第三个断点暂停，附加到命令行包含 `CalculatorMcpServer.dll` 的 `dotnet` 子进程，在 [CalculatorMcpTools.cs](mcp/CalculatorMcpServer/Tools/CalculatorMcpTools.cs) 的 `return Calculator.Calculate(expression);` 处打断点，再继续执行。

### 用 PowerShell 更换算式

在仓库根目录执行下面任一条命令。每次运行建立一次连接，程序离开 `await using` 作用域时释放客户端和连接。

```powershell
dotnet run --project .\mcp\CalculatorMcpClient
dotnet run --project .\mcp\CalculatorMcpClient -- "18 × 7 ÷ 2 × 6"
dotnet run --project .\mcp\CalculatorMcpClient -- "1 / 0"
```

第二条预期得到 `378`。第三条预期收到 `IsError = true` 和“除数不能为零。”，说明服务端收到了调用。若建立连接或发送请求时抛出异常，客户端会输出“MCP 连接或调用失败”，可结合带有 `[Server]` 前缀的标准错误日志排查。

## 第五课 5.8　把 MCP 计算器接入网站的 ToolRegistry

在 Visual Studio 里启动根目录的 **StudyAgent.csproj**，确保本机 Ollama 可用。网站自己充当 MCP Client，无需另开 5.7 的控制台。以下步骤假设已切换到 STDIO，无需单独启动 Server。保留仓库中的 HTTP 配置时，先按 [交接指南](HANDOFF.md) 启动 Server。

```text
首次提问或重连 → GetToolsAsync → tools/list → 选出 calculate → Adapt → AgentTool
每次提问 → ToolRegistry → 把工具定义发给 Qwen
模型请求 calculate → Resolve → ExecuteAsync → tools/call → Calculation → 模型和网页
```

1. [Program.cs](Program.cs) 通过 [McpRegistration](McpIntegration/McpRegistration.cs) 把 [McpToolProvider](McpIntegration/McpToolProvider.cs) 注册为单例。第一次提问会建立 STDIO 连接，哪怕问题无需计算。后续请求复用连接和工具说明。并发初始化由 `SemaphoreSlim` 保护，网站退出时 DI 释放连接。
2. `GetToolsAsync` 只采用服务端返回的 `calculate`。在 `Adapt` 里，`Name`、`Description` 和 `InputSchema` 组成模型看到的说明。委托保存了调用方法，此时还没有发送算式。
3. [ToolRegistry.cs](ToolRegistry.cs) 每次提问只注册一个计算器，词典、日期和教材检索仍在网站内执行。每次提问的检索状态各自独立。
4. [ChatAgent.cs](ChatAgent.cs) 按原来的方式执行模型请求的工具。若模型选择计算器，`remote.CallAsync` 向发现该工具的服务端发送算式。工具错误与成功结果都转换成原来的 `Calculation`，沿用原有对话历史和 `tool_call_id`。

在网页中新建对话，输入“请使用计算器计算 167 × 8 − 36”。看到 **MCP 计算器** 和 `1300` 才能确认此次计算走通 MCP。只看到答案时，无法据此判断工具是否执行。

- 连接或发现失败时，网站记录警告，本次提问改用 **本地计算器**，下次提问再尝试连接。旧记录没有 `viaMcp` 字段，仍显示原来的标签。
- 已发送的调用失败时，适配器把错误交回模型，不会偷偷重算。连接发现和单次调用分别有 30 秒超时。SDK 报告连接结束后，下次提问重新发现工具。HTTP 服务停机可能到调用时才被察觉。
- 离线检查中的 `CheckMcpCalculatorAsync` 用模拟回复验证注册、参数、工具错误和结果回传，不会启动子进程。

## 第五课 5.10.4　用配置切换 STDIO 和 Streamable HTTP

只编辑仓库根目录的 [appsettings.json](appsettings.json)。当前仓库使用下方的 `StreamableHttp` 配置。省略传输模式时，代码默认选择 `Stdio`。

```json
{
  "Mcp": {
    "Transport": "StreamableHttp",
    "Endpoint": "http://localhost:5100/mcp"
  }
}
```

网站从 ASP.NET Core 配置中读取该节。独立 Server 和 Console Client 在构建时链接并复制同一个配置文件，启动时从各自输出目录读取一次。切换前停止旧进程，保存根配置后重新生成并启动需要的项目。不要直接改 `bin` 里的副本。这个练习只允许本机回环 HTTP 地址和固定的 `/mcp` 路径，端口被占用时可在根配置中换一个空闲端口。

| Transport | 谁启动 Server | Client 如何连接 |
| --- | --- | --- |
| `Stdio` | 网站或 Console Client 通过 SDK 启动子进程 | 通过标准输入输出通信，退出时释放子进程 |
| `StreamableHttp` | 手动启动一个独立的 ASP.NET Core 服务 | 网站和 Console Client 可以分别访问同一个 HTTP 服务 |

### 顺着代码读一遍

1. [McpOptions.cs](mcp/McpOptions.cs) 统一解析并检查配置。拼错模式会直接报错。
2. [Server 的 Program.cs](mcp/CalculatorMcpServer/Program.cs) 根据模式选择入口。HTTP 分支将 `http://localhost:5100` 用作监听地址，用 `MapMcp("/mcp")` 映射协议路由。计算器不需要跨请求保存会话状态。两种入口都用 `WithToolsFromAssembly()` 发现同一个 [calculate 工具](mcp/CalculatorMcpServer/Tools/CalculatorMcpTools.cs)。
3. [McpClientFactory.cs](mcp/Client/McpClientFactory.cs) 的 `CreateTransport` 返回 `StdioClientTransport` 或 `HttpClientTransport`，后者显式指定 `StreamableHttp`。之后的 `McpClient.CreateAsync`、工具发现和调用流程相同。
4. [McpRegistration.cs](McpIntegration/McpRegistration.cs) 只将 `calculate` 接入网站。网页保留每次工具调用的传输方式，切换配置不会改变旧对话的标签。

### 在 Visual Studio 里验证 HTTP

1. 配置 `StreamableHttp` 后，先打开 [CalculatorMcpServer.csproj](mcp/CalculatorMcpServer/CalculatorMcpServer.csproj)，用项目自身的配置按 Ctrl+F5。观察控制台的监听地址，保留该窗口。直接用浏览器访问 `/mcp` 只会发送普通 GET，无法验证 MCP 工具调用。
2. 可选的独立检查是在另一个 Visual Studio 窗口运行 [CalculatorMcpClient.csproj](mcp/CalculatorMcpClient/CalculatorMcpClient.csproj)。预期显示 Streamable HTTP、发现 `calculate`、输出 `167 * 8 - 36 = 1300`。这一步无需 Ollama。
3. 要从网页验证，确保 Ollama 可用，在另一个窗口启动 [StudyAgent.csproj](StudyAgent.csproj)。新建对话并问“请用计算器算 63 × 13”。预期看到 **MCP 计算器（Streamable HTTP）** 和 `819`。只看到最终答案不能证明模型调用了工具。
4. 如显示“本地计算器”，检查网站的连接或工具发现警告，确认 Server 已启动、地址一致。HTTP 模式不会自动启动 STDIO 子进程。若调用报错，查看 HTTP 服务端日志。网站原有的连接或发现失败回退机制仍然保留。
5. 切回 `Stdio` 时，关闭独立 HTTP 服务，修改根配置并重新生成网站。只启动网站，重复提问，预期看到 **MCP 计算器（STDIO）**。

## 第五课 5.12　MCP 架构重构

以“请用计算器算 63 × 13”为例，按下面的顺序读代码。

| 什么时候 | 代码入口 | 这一步负责什么 |
| --- | --- | --- |
| 网站配置依赖时 | [McpRegistration](McpIntegration/McpRegistration.cs) | 把服务端配置和允许的适配器配对。当前仅注册计算器，尚未连接。 |
| 第一次提问时 | [McpToolProvider](McpIntegration/McpToolProvider.cs) → [McpClientManager](McpIntegration/McpClientManager.cs) | 通过工厂建连，执行 `tools/list`。按允许的名称筛选，缓存绑定到当前连接的工具。 |
| 每次提问时 | [ToolRegistry](ToolRegistry.cs) | 合并 MCP 和本地工具，拒绝重名，给模型发送工具定义。后续提问仍由模型选择。 |
| 模型要求计算时 | [CalculatorToolAdapter](McpIntegration/CalculatorToolAdapter.cs) | 校验 `expression`，委托 SDK 执行 `tools/call`，将结果转换成原有的 `Calculation`。 |
| 服务端处理时 | [CalculatorMcpTools](mcp/CalculatorMcpServer/Tools/CalculatorMcpTools.cs) | 执行同一份 C# 计算逻辑并返回 `819`。 |

### 将来改哪里

- **增加同一服务端的工具**。在 Server 的 `Tools/` 中实现，在网站编写 `IMcpToolAdapter` 并加入该服务端的注册列表。只改服务端，网站不会自动开放新工具。
- **增加第二个服务端**。在 `AddStudyMcp` 中为它提供独立的 `McpServerRegistration` 和适配器，再调一次 `AddMcpTools`。每个服务端有独立的连接和缓存。若采用 STDIO，还需要把对应的服务端程序放入构建输出。当前配置文件只定义计算器。
- **提供资料或模板**。STDIO 和 HTTP 共用 [ServerCapabilities](mcp/CalculatorMcpServer/ServerCapabilities.cs)。[Resources](mcp/CalculatorMcpServer/Resources/README.md) 和 [Prompts](mcp/CalculatorMcpServer/Prompts/README.md) 已有扫描入口，暂无具体实现。现有 RAG 和系统提示词仍在网站中。
- **接入 HTTP 身份认证**。客户端的 [OAuth 选项](mcp/Client/McpServerRegistration.cs) 当前为空。[McpHttpSecurity](mcp/CalculatorMcpServer/Security/McpHttpSecurity.cs) 保留来源检查并接入认证、授权中间件，[HttpServer](mcp/CalculatorMcpServer/Transport/HttpServer.cs) 注册了 MCP 授权过滤器。目前未配置令牌校验和强制授权策略，仍允许本机匿名访问。未来如按用户授权，连接和缓存也要按身份隔离。

## 在新 Windows 电脑上安装

1. 安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 和 [Ollama for Windows](https://ollama.com/download/windows)。
2. 将项目代码复制到新电脑，例如 `C:\AIStudy\StudyAgent20261221`。保留 `History/Migrations`。不需要复制 `bin`、`obj` 或 `.git`，如不打算转移历史，请排除 `App_Data`。
3. 启动 Ollama。打开一个新的 PowerShell 窗口，下载聊天和教材检索所用的本地模型。

   ```powershell
   ollama pull qwen3-vl:8b-instruct
   ollama pull qwen3-embedding:0.6b
   ```

   聊天模型约 6.2 GB，向量模型约 639 MB。模型默认存储在 Windows 当前用户目录下的 `.ollama`，如果希望改位置，请参考 [Ollama Windows 文档](https://docs.ollama.com/windows) 中的 `OLLAMA_MODELS` 设置。

4. 确认模型可用：

   ```powershell
   ollama list
   ```

## 启动网页

确保 Ollama 已启动。如果保留 `StreamableHttp`，先按 [交接指南](HANDOFF.md) 启动计算器服务。以下命令适合在可信家庭网络内用手机访问。仅在电脑上体验时，优先使用交接指南中的回环地址。

```powershell
cd C:\AIStudy\StudyAgent20261221
dotnet run --urls http://0.0.0.0:5080
```

等待出现 `Now listening on: http://0.0.0.0:5080`。在电脑浏览器打开 `http://localhost:5080`。运行期间保持这个 PowerShell 窗口打开；按 `Ctrl+C` 停止网页。首次运行会构建项目，可能稍慢。

## 用 iPhone 访问

1. 让 iPhone 和电脑连接同一个家庭 Wi-Fi，电脑保持开机，Ollama 和上面的网页进程保持运行。
2. 在电脑的另一个 PowerShell 窗口输入 `ipconfig`，找到正在使用的 Wi-Fi 适配器的 IPv4 地址，例如 `192.168.1.23`。
3. 在 iPhone Safari 输入 `http://192.168.1.23:5080`，把示例 IP 换成你电脑的实际地址。点击“添加照片”，选择拍照或照片图库（具体选项取决于 iOS 版本和权限）。
4. 如果电脑能打开而手机不能，先检查两台设备是否在同一 Wi-Fi、IP 是否正确、VPN 或路由器的客户端隔离是否阻止设备互访。Windows 防火墙出现询问时，只在你信任的**专用网络**允许该应用；如需手动配置，仅为 TCP 5080 的专用网络创建入站规则，不要关闭整个防火墙。

网页使用家庭网络中的 HTTP。此版本没有登录、加密或访问控制，**只应在可信的家庭网络上使用**；不要配置路由器端口转发，也不要直接暴露到互联网。对于远程使用，需要先加入 HTTPS、身份验证及其他安全措施。

## 模型设置与常见问题

- 模型名和本机 Ollama 地址可在 `appsettings.json` 修改；修改后重启网页。Ollama 只需监听本机，不需要向家庭网络开放 11434 端口。
- 如果看到无法连接 Ollama，请确认 Ollama 已启动，且 `ollama list` 中有配置的模型。
- 本机 Intel 集显测试采用 CPU：短文字约几十秒，图片可能超过两分钟；换有兼容独显的电脑后应重新测试。
- 侧栏加载已保存的问答。以前版本只存在旧页面内存里的消息无法自动恢复。照片经浏览器缩放后供当次模型请求使用，后续看图请重新上传。
