# Resources

这里预留给可通过 URI 读取的资料，例如某一版数学讲义。当前没有公开任何资源。

以后在这个项目里给资源类加上 `[McpServerResourceType]`，给读取方法加上 `[McpServerResource]`。
[ServerCapabilities](../ServerCapabilities.cs) 会扫描程序集。网站需要单独决定读哪份资料、何时放入上下文。
