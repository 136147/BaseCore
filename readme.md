## Core 核心扩展 ##

动作方法名
以 Post/Add/Create/Insert/Submit/Change 开头，则添加 [HttpPost] 特性。
以 GetAll/GetList/Get/Find/Fetch/Query 开头，则添加 [HttpGet] 特性。
以 Put/Update 开头，则添加 [HttpPut] 特性。
以 Delete/Remove/Clear 开头，则添加 [HttpDelete] 特性。
以 Patch 开头，则添加 [HttpPatch] 特性
支持自定义配置
如果不在上面约定中，则默认添加 [HttpPost] 特性。支持自定义配置
