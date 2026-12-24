# 从源码构建 ezdrop

只在需要生成安装包的开发电脑上执行。使用 Git 克隆仓库，在根目录打开 PowerShell。以下构建过程不会把 USB 网卡切换成 WinUSB。

## 依赖

- Windows x64、Git、PowerShell 7，系统自带的 Windows PowerShell 5.1。
- x64 CPython 3.12（`python` 命令）、.NET 10 SDK 和对应的 Windows Desktop 运行时。
- Visual Studio 2022 Build Tools，C++ 桌面工作负载、MSVC v143、Windows SDK、CMake 与 Ninja。脚本按默认 Build Tools 安装目录定位。
- 7-Zip 放在 `C:\Program Files\7-Zip`。构建安装器还需要 Inno Setup 6，测试使用 6.7.3。
- 初次构建需要访问 GitHub、PyPI、NuGet 以及微软 WDK 下载地址。源包清单在 `src/installer`，无线层单独按 `radio/devourer-files.json` 核对 Git 对象。

## 准备

```powershell
python --version
.\src\tools\bootstrap-ci.ps1
python -B .\scripts\fetch-build-inputs.py
python -B .\scripts\fetch-radio-sources.py
```

第一条准备脚本检查编译器和 TAP 安装文件的哈希及签名，创建 `deps/airdrop-venv` 并安装固定版本的 Python 包。它不带 `-Install` 参数。其余脚本准备 OWL、radiotap、GoogleTest、libusb、libwdi、WDK 和 OpenIPC 等输入。下载遇到哈希不一致时停下核对，保留本地修改。

已有完整缓存时可用 `fetch-build-inputs.py --offline` 和 `fetch-radio-sources.py --verify` 校验。使用 `fetch-build-inputs.py --inno` 可额外下载和校验 Inno Setup 安装程序，由用户自行安装。

## 编译和测试

```powershell
.\scripts\Build-Protocol.ps1
.\scripts\Build-Radio.ps1
.\scripts\Build-UsbHelper.ps1
.\scripts\Package-LocalApp.ps1

.\deps\airdrop-venv\Scripts\python.exe -X utf8 -B -m unittest discover -s src/tests -p 'test_*.py'
dotnet build/bundle/ezdrop.dll --self-test
dotnet build/bundle/ezdrop.dll --shell-self-test
dotnet build/bundle/ezdrop.dll --render --demo
dotnet build/bundle/ezdrop.dll --render --demo --dark
```

协议脚本使用临时目录中的英文路径映射规避 MinGW 对中文路径的限制。仅在同一源码目录下复用映射。原生回归会跳过真实 TAP 往返。无线构建脚本应用 RTL8821C 补丁、校验 344 个输入，生成独立进程，再测试设备筛选和参数拒绝。USB 助手只编译 x64 目标，libwdi 的 32 位不兼容提示符合预期。

本地测试目录为 `build/bundle`，依赖开发环境。渲染命令会打开短暂的模拟窗口，输出 `preview*.png`。需要保留两套预览时先把浅色文件移到另一个目录。预览不访问真实无线电，不发送文件。

在管理员 PowerShell 中可另行运行 `.\installer\test-assistant.ps1`。它将设备、启动进程和配置操作替换为模拟对象，用于首次安装、重复安装、热插拔与拒绝不明确的网卡。

## 离线安装包

```powershell
$env:EZDROP_ISCC = 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
.\deps\airdrop-venv\Scripts\python.exe -B .\installer\build-assistant.py
Get-FileHash .\dist\ezdrop-setup-0.5.3-Windows-x64.exe -Algorithm SHA256
```

也可把 Inno Setup 编译器放到 `build/inno-compiler`。打包时校验无线进程和 TAP 输入，只采集 Git 跟踪且符合清单的项目源码，额外附带经核验的重建依赖。新增源码需要先检查并纳入 Git，再重新构建。生成的安装包没有代码签名，安装时可取消网卡配置、桌面快捷方式和右键菜单。

重新构建前确保所有脚本都来自同一份检出。若切换固定依赖版本，建议使用干净的工作目录。重新分发前还需单独完成签名和许可证核查。
