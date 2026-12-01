# 《来自月亮的 Z》WebGL 公开试玩部署与运维手册

## 1. 本机 Mac 首次准备

1. 在 Unity Hub 为 `6000.3.27f1` 勾选安装 **WebGL Build Support** 模块。
2. 安装上传依赖（仅用于同步火山引擎 TOS）：
   ```bash
   cd unity-sideview/Tools/WebGL && npm install
   ```
3. 复制环境变量模板到本机私有目录（绝不提交仓库）：
   ```bash
   mkdir -p ~/.config/project-z
   cp unity-sideview/Tools/WebGL/web-deploy.env.example ~/.config/project-z/web-deploy.env
   ```
   填入火山引擎 IAM 子账号的 `TOS_ACCESS_KEY_ID`、`TOS_SECRET_ACCESS_KEY`、`TOS_BUCKET` 与加速域名 `CDN_BASE_URL`。

## 2. 火山引擎 TOS + CDN 一次性配置

1. 在火山引擎 `cn-beijing` 创建私有读 TOS 桶（例如 `project-z-web-assets`）。
2. 在火山 CDN 绑定加速域名（例如 `z-assets.litingyi.com`），源站选择该 TOS 私有桶并开启回源授权、配置 HTTPS 证书。
3. 在 CDN/TOS 配置 CORS 规则：允许来源 `https://litingyi.com`，允许方法 `GET, HEAD, OPTIONS`。

## 3. `openclaw` 服务器一次性配置

1. 创建公开试玩口令配置文件 `/etc/project-z-cloud/public-access.json`（可参考 `public-access.example.json`，修改 `passcodes` 即可热生效，无需重启服务）。
2. 部署 systemd 服务 `project-z-public-web.service` 至 `/etc/systemd/system/` 并启动：
   ```bash
   systemctl daemon-reload
   systemctl enable --now project-z-public-web.service
   ```
3. 将 `nginx-project-z-web.conf` 拷入 `/etc/nginx/snippets/project-z-web.conf`，在 `/etc/nginx/sites-available/litingyi.com` 的 443 server 块中添加：
   ```nginx
   include /etc/nginx/snippets/project-z-web.conf;
   ```
   然后运行 `nginx -t && systemctl reload nginx`。

## 4. 日常一键发布（每次更新合并进 main 后）

```bash
node unity-sideview/Tools/WebGL/deploy-web.mjs
```

常用参数：
- `--dry-run`：演练流程不实际构建或上传；
- `--skip-build`：复用现有 `Builds/WebGL` 直接上传发布；
- `--skip-tos`：跳过火山 TOS 上传（联调用）。
