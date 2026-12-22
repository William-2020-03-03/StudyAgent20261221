# 小小学习助手

一个给小学五年级孩子使用的本地 AI 问答网页。支持多轮文字提问、选择或拍摄图片，并在同一浏览器页面中切换对话。后端使用 ASP.NET Core，通过本机 Ollama 调用 Qwen3-VL 模型。

## 工作原理

```text
iPhone 浏览器 → 家庭 Wi-Fi → ASP.NET Core（电脑）→ Ollama（同一台电脑）→ 本地模型
```

题目和图片由你的电脑本地处理；首次下载模型需要联网。网页不会将聊天或图片写入数据库或浏览器的长期存储；刷新或关闭页面后对话会消失。页面在打开期间使用内存保存对话。模型可能看错题或算错，请核对重要答案。

## 第一课：模型如何使用计算器

先在 [ChatAgent.cs](ChatAgent.cs) 找到 `ReplyAsync`。从浏览器看，孩子点一次发送，网页只请求一次 `/api/chat`。在后端，这一次请求可以和模型对话多轮。

1. **告诉模型有什么工具。** [CalculatorTool.cs](CalculatorTool.cs) 的 `Definition` 描述了工具名 `calculate` 和参数 `expression`。[ChatAgent.cs](ChatAgent.cs) 的 `AskModelAsync` 把说明放进发给 Ollama 的 `tools` 数组。模型只接收说明，看不到 C# 源码。
2. **让模型选择。** 模型可以直接返回文字，也可以在 `message.tool_calls` 里请求计算。代码没有根据问题里有没有数字来决定是否调用。模型也可能跳过工具。
3. **执行请求。** C# 检查工具名和参数，[Calculator.cs](Calculator.cs) 只解析四则运算、括号、小数和正负号。算式最多 120 个字符。计算中间值保留分数，最终结果能在 12 位小数内精确表示时用十进制显示，其余显示约分后的分数。
4. **把结果交回模型。** 保留带有工具请求的 `assistant` 消息，然后追加一条 `role: "tool"` 的消息。模型再看一次完整对话，给出讲解或继续调用。最多允许三轮，每轮最多四次计算。超限时后端停止本次请求。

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

此时文字内容为空也正常。C# 算出 `1300`，把算式和结果发回模型。工具结果只在这次后端循环中传递。网页把计算记录和模型讲解分开展示，后续追问仍发送原来的文字和图片历史。工具调用会增加模型往返次数，图片题可能更慢。为容纳工具说明和返回记录，单次模型请求的上下文设置由 2048 调整为 4096。

### 不启动网站也能练习

在项目根目录打开 PowerShell，运行下面的离线检查。它使用模拟的 Ollama 回复，无需安装或启动模型。

```powershell
dotnet run --project tests/AgentChecks.csproj
```

看到 `All offline calculator and agent checks passed.` 表示离线检查通过。打开 [tests/Program.cs](tests/Program.cs)，找到 `new FakeOllama(calculate, answer)`。这里预设了两次模型回复，第一次请求计算，第二次给出答案。中间实际执行 C# 计算。想看具体过程，可以把 `tests/AgentChecks.csproj` 作为调试项目，在下列位置依次打断点。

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

3. 浏览器打开 [本机学习助手](http://127.0.0.1:5081)，分别新建对话，试试“167 × 8 − 36 等于多少？”和“为什么天空是蓝色的？”。观察回答上方是否有“本地计算器”记录。也可以用浏览器开发者工具查看 `/api/chat` 返回的 `calculations` 数组。数组为空表示该次回答没执行计算器。
4. 如果数学题没有调用工具，试试明确要求“请使用计算器计算 167 × 8 − 36”。仍无记录时，先检查是否运行了新版，再看 Ollama 返回的 `message.tool_calls`。如果模型只生成了看起来像工具调用的普通文字，后端不会执行它。拍照时要对照原题核对算式，模型可能误读图片或在解释时抄错结果。
5. 测试结束后，在启动网页的 PowerShell 中按 Ctrl+C。下面的局域网启动方式留给需要手机访问时使用。

## 在新 Windows 电脑上安装

1. 安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 和 [Ollama for Windows](https://ollama.com/download/windows)。
2. 将整个项目目录复制到新电脑，例如 `C:\AIStudy\StudyAgent20261221`。不需要复制 `bin`、`obj` 或 `.git`。
3. 启动 Ollama。打开一个新的 PowerShell 窗口，下载模型：

   ```powershell
   ollama pull qwen3-vl:8b-instruct
   ```

   模型约 6.2 GB。等待下载完成。模型默认存储在 Windows 当前用户目录下的 `.ollama`；如果希望改位置，请参考 [Ollama Windows 文档](https://docs.ollama.com/windows) 中的 `OLLAMA_MODELS` 设置。

4. 确认模型可用：

   ```powershell
   ollama list
   ```

## 启动网页

确保 Ollama 已启动，然后打开 PowerShell：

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
- 页面会保留最近 10 条消息作为上下文，刷新或关闭即清空。图片经浏览器缩放后发送给本地模型，过于模糊或复杂的题目请重新拍摄。
- Windows 防火墙规则、Ollama 自身的日志以及系统临时文件由各自的软件管理；本项目不主动保存聊天和上传图片。
