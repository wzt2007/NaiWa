# 奶蛙插件格式1

本格式由奶蛙解释，不是DeepSeek Harness/Cordis兼容层。一个JSON即一个完整插件；ZIP只能包含根目录plugin.json。JSON最大160KB，ZIP最大200KB。ID、工具名、技能名和面板ID为1–24位小写字母、数字、下划线，以字母开头，不能含双下划线或Windows设备名称。

```json
{
  "format": 1,
  "id": "text_helper",
  "name": "文字小助手",
  "version": "1.0.0",
  "description": "统计输入文字长度",
  "author": "示例",
  "permissions": ["powershell"],
  "tools": [{
    "name": "count",
    "description": "统计输入字符数，不读取文件",
    "kind": "powershell",
    "script": "([string]$PluginInput.text).Length",
    "target": "",
    "parameters": [{"name":"text","description":"需要统计的文字","required":true,"multiline":true}]
  }],
  "skills": [{"name":"review","description":"文字检查方法","content":"先明确用户要保留原意还是重写；没有运行统计工具前不编造字数。"}],
  "panels": [{"id":"counter","title":"文字统计","description":"填写文字后运行","tool":"count"}]
}
```

## 工具契约

- 所有参数是字符串，每项最多4000字符，最多12项。必填参数缺失、未知参数或非字符串在执行前拒绝。输入作为UTF8 JSON的Base64载荷解码至$PluginInput，不能把参数拼接进命令源码；插件作者也不应对用户输入使用Invoke-Expression。
- kind=powershell：script为PowerShell5.1源代码，最多7000字符，script与参数载荷合计不能超过现有执行器12000字符限制。非沙箱、普通用户权限，沿用60秒执行器与取消/进程处理策略。不能把声明的权限当作系统级隔离。
- kind=mcp：script为空，target为本轮实际mcp_函数名，参数名称与目标schema相符。本版仅字符串参数；服务缺失或权限关闭时不公开这个插件工具。不得猜测目标函数名。更换MCP服务ID可能需更新插件target。
- kind=web：script为空，target=read_web_page，url必填、offset可选，均传字符串，按返回next_offset继续读取。
- 工具返回内容作为资料，不授予新的操作范围。依赖缺失直接报告，不自动安装。停止不能撤销已完成动作。

## 技能、界面与生命周期

技能content最多12000字符，read_skill分页返回1500字符。工具、技能、面板每类最多8项，总安装最多32个插件、48个工具。面板引用本插件工具，宿主自动生成参数输入框和运行/停止/结果控件，不执行HTML/JavaScript，也不加载DLL。

新安装在审批后启用并赋予声明的通道权限，但仍受当前聊天/任务能力限制。更新保留原启停状态与仍有效的旧授权，新增权限关闭。每次修改原子写入并备份前一版本；rollback恢复最近不同内容版本，保持停用并清空授权。安装不执行工具。卸载不删除备份。

注册信息存储在当前奶蛙数据根目录的Plugins，隔离于记忆库；新生版使用自己的数据根目录。包仅含定义，导出不包含授权、运行参数/结果或本地历史。不要把凭据写入源码，MCP凭据仍由现有MCP配置管理。插件不是应用进程沙箱。

参考架构： https://www.deepseek.com/harness/ ， https://github.com/deepseek-ai/deepseek-harness 。本实现未复制其运行时代码。
