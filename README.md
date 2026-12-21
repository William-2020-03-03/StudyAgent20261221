# 小小学习助手

一个给小学五年级孩子使用的本地 AI 问答网页。支持多轮文字提问、选择或拍摄图片，并在同一浏览器页面中切换对话。后端使用 ASP.NET Core，通过本机 Ollama 调用 Qwen3-VL 模型。

## 工作原理

```text
iPhone 浏览器 → 家庭 Wi-Fi → ASP.NET Core（电脑）→ Ollama（同一台电脑）→ 本地模型
```

题目和图片由你的电脑本地处理；首次下载模型需要联网。网页不会将聊天或图片写入数据库或浏览器的长期存储；刷新或关闭页面后对话会消失。页面在打开期间使用内存保存对话。模型可能看错题或算错，请核对重要答案。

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
