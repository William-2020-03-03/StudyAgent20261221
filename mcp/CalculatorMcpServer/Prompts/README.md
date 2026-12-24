# Prompts

这里预留给用户主动选择的提示词模板，例如“按五年级水平讲解这道题”。当前没有公开任何模板。

以后在这个项目里给模板类加上 `[McpServerPromptType]`，给生成消息的方法加上 `[McpServerPrompt]`。
[ServerCapabilities](../ServerCapabilities.cs) 会扫描程序集。网站仍要显式选择模板，现有系统提示词保持不变。
