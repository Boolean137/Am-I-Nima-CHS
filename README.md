<div align="center">

# 《Am I Nima》简体中文汉化补丁 & 中文模糊搜索插件

**无需修改游戏原文件的轻量级外挂汉化方案 · 附带自研中文模糊搜索插件**

![Release](https://img.shields.io/badge/Release-v1.0-32e79a?style=flat-square)
![Framework](https://img.shields.io/badge/Framework-BepInEx_5.x_%2B_XUnity-blue?style=flat-square)
![Search Plugin](https://img.shields.io/badge/Plugin-NimaChineseSearch-orange?style=flat-square)
![PRs Welcome](https://img.shields.io/badge/PRs-Welcome-brightgreen?style=flat-square)
![License](https://img.shields.io/badge/License-MIT-lightgrey?style=flat-square)

[**📥 点击前往下载最新版补丁 (.zip)**](https://github.com/Boolean137/Am-I-Nima-CHS/releases/latest) · [**🐛 报错 / 纠错反馈 (Issues)**](https://github.com/Boolean137/Am-I-Nima-CHS/issues) · [**🤝 参与词典完善 (Pull Requests)**](https://github.com/Boolean137/Am-I-Nima-CHS/pulls)

</div>

---

> [!IMPORTANT]
> **下载提示**：进入 [**Releases 下载页**](https://github.com/Boolean137/Am-I-Nima-CHS/releases/latest) 后，请下载 **Assets** 里的 **`Am_I_Nima_CHS_Patch_v1.0.zip`**，**切勿下载** `Source code (zip)`！  
> *国内玩家若访问 GitHub 较慢，可使用 Steam++ (Watt Toolkit) 加速。*

---

## 📊 汉化进度一览

| 模块 | 状态 | 说明 |
| :--- | :---: | :--- |
| **主线/分支剧情对话 & 选项** | ✅ 100% | 全部 **11,263** 条台词与对话选项精翻校对完成 |
| **核心概念词卡 (Elements)** | ✅ 100% | 全部 **445** 个词汇卡片统一术语 |
| **主菜单 / 读档存档 / 动态正则** | ✅ 完成 | 包含天数、轮回、游玩时长、词汇数动态文本 |
| **中文 & 模糊搜索增强** | ✅ 完成 | 内置自研 `NimaChineseSearch.dll`，支持搜中文与跳字模糊匹配 |
| **部分次要系统 UI** | 🟡 暂未汉化 | 如暂停菜单 (`RESUME`/`MAIN MENU`)、设置页 (`GAMEPLAY`/`AUDIO`)、搜索栏 `Search...` 及部分悬浮提示 (`Word History`) 等，不影响游玩 |

> [!NOTE]
> 作者本人目前暂无继续补齐上述剩余次要 UI 文本的计划。本仓库已开源全部词典文件，**非常欢迎有兴趣的朋友提交 PR 或 Issue 一起把补丁打磨得更完美！**

---

## ✨ 核心特性

- 🔍 **自研搜索插件 (`NimaChineseSearch.dll`)**：
  - 原版仅支持英文关键词搜索，本插件在底层挂载 Harmony Hook，完美支持：
    - **中文精确搜索**：搜 `妈妈` → 命中 `妈妈`
    - **中文部分字匹配**：搜 `妈` → 命中 `妈妈`
    - **空格多词 & 跳字模糊匹配**：搜 `番茄 男` → 命中 `番茄男孩`；搜 `海学家` → 命中 `海洋生物学家`
    - **英文原词兼容**：依然保留全部英文原词与游戏自带同义词搜索
- 🛡️ **免疫游戏小更新**：基于 `BepInEx + XUnity.AutoTranslator` 运行时注入，**零修改游戏原文件**，Steam 更新后不易失效。
- 📂 **模块化词典结构**：词库拆分为 `01_Elements.txt`、`02_Speakers.txt`、`03_UI_and_Regex.txt`、`04_Dialogue_and_Choices.txt`，方便查错与社区协作。

---

## 📦 安装与卸载

### 安装完整汉化
1. 在 Steam 游戏库右键《Am I Nima》→ **管理** → **浏览本地文件**，打开游戏根目录（`Am I Nima.exe` 所在目录）。
2. 将 `Am_I_Nima_CHS_Patch_v1.0.zip` 内的**所有文件与文件夹**直接解压覆盖到游戏根目录。
3. 直接启动游戏即可游玩！

### 卸载还原
删除游戏根目录下的 `BepInEx` 文件夹、`winhttp.dll`、`doorstop_config.ini`、`arialuni_sdf_u2022`（以及 `.doorstop_version` 如有），即可秒还原为纯正原版，**不会影响任何游戏存档**。

---

## 🧩 进阶：只使用“中文/模糊搜索插件”，不用本汉化补丁

<details>
<summary><b>👉 点击展开：单独使用搜索功能的两种方法</b></summary>

#### 情况一：你在使用其他作者的 `BepInEx + XUnity` 翻译补丁（中文或其他语言）
只需从本补丁压缩包内单独取出：
```text
BepInEx/plugins/NimaChineseSearch.dll
```
放入你游戏目录对应的 `BepInEx/plugins/` 文件夹即可。插件会自动扫描 `BepInEx/Translation/<任意语言>/Text/*.txt` 并自适应你的词库译名。

#### 情况二：你想游玩英文原版，但希望搜索框能用中文（或模糊英文）搜词卡
将本压缩包解压到游戏根目录后，删除以下文件即可保留英文界面，仅启用搜索增强：
1. 删除根目录的 `arialuni_sdf_u2022`
2. 删除 `BepInEx/plugins/XUnity.AutoTranslator` 文件夹
3. 删除 `BepInEx/Translation/zh/Text/` 下的 `02_Speakers.txt`、`03_UI_and_Regex.txt`、`04_Dialogue_and_Choices.txt`  
   *(保留 `01_Elements.txt` 作为中文搜索索引；若只需英文模糊搜索，也可一并删除)*

</details>

---

## 📸 实机效果预览

<!-- 小技巧：在 GitHub 网页编辑 README.md 时，直接把游戏截图从电脑拖到这里，GitHub 会自动帮你上传生成图片链接！ -->

---

## 🤝 参与共建（欢迎完善剩余 UI）

1. 想补充设置菜单、暂停按钮等剩余英文 UI 翻译？直接点击进入本仓库的 [`zh/Text/03_UI_and_Regex.txt`](zh/Text/03_UI_and_Regex.txt)，点右上角小铅笔在线补充 `英文=中文` 并提交 **Pull Request** 即可。
2. `NimaChineseSearch.cs` 插件源码已在本仓库完全开源，欢迎安全审计或二次开发。

---

## 👥 制作与致谢

- **制作 / 统筹 / 校对**：**Azure**
- **技术顾问与流程指导**：**Google Gemini**
- **文本本地化辅助**：**Gemini 4 Carbon**
- **底层开源项目**：[BepInEx](https://github.com/BepInEx/BepInEx) · [XUnity.AutoTranslator](https://github.com/bbepis/XUnity.AutoTranslator) · [Harmony](https://github.com/pardeike/Harmony)
