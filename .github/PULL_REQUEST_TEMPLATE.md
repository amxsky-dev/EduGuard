## 变更说明

<!-- 简述本次改动及关联 Issue，例如 Closes #123 -->

## 变更类型

- [ ] Bug 修复
- [ ] 新功能
- [ ] 文档 / 配置 / 脚本
- [ ] 重构或性能优化

## 涉及模块

- [ ] 教师端 (`EduGuard.Server/`)
- [ ] 学生端 (`EduGuard.Client/`)
- [ ] 分发与运维脚本 (`*.bat`, `学生端分发包_云管托盘版/`)
- [ ] 构建工作流 / 文档 (`.github/`, `README.md`)

## 自检清单

- [ ] Windows 下 `dotnet build EduGuard.sln -c Debug` 通过（涉及客户端时）
- [ ] `start_server.bat` 启动教师端并验证策略下发/解控正常（涉及服务端时）
- [ ] 未提交 `config.json`、`store.json` 中的个人密码或局域网敏感信息
- [ ] 已同步更新 README 中的配置或部署说明（如有变化）
