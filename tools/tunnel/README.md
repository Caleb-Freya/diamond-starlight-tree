# 本地隧道工具（不随仓库提交）

托盘程序的公网映射会按顺序查找本目录下的两个可选文件。因为体积较大 / 属于本机数据，它们不纳入 Git 仓库：

- `tmole.exe`：Tunnelmole 命令行工具，Cloudflare 快速隧道不可用时的备用方案；也可以用环境变量 `STARLIGHT_TMOLE` 指定路径。
- `proxies.txt`：每行一个 `host:port` 的公共代理列表，仅在 Cloudflare 快速隧道接口返回 429 时用于中转一次请求；也可以用环境变量 `STARLIGHT_PROXY_LIST` 指定路径。

缺少这两个文件不影响页面与本地托盘功能，只是对应的兜底能力不可用。
