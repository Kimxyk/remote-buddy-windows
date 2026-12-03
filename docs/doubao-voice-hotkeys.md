# 豆包语音快捷键与 USB/IP 虚拟键盘

## 为什么普通模拟按键会失败

豆包的「长按模式」区分左右修饰键，并分别响应按下与松开。Windows 的低级键盘钩子可以看到这些信息，还可以从 `LLKHF_INJECTED` 辨别软件模拟的按键。参考项目记录了豆包语音路径会忽略带此标志的事件。豆包没有公开当前版本的内部判定规则。 [Windows 低级键盘钩子](https://learn.microsoft.com/en-us/windows/win32/winmsg/lowlevelkeyboardproc) · [Windows 按键事件标志](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-kbdllhookstruct) · [参考项目记录](https://github.com/BenjmSek/windows-remote-mic-app/blob/53fa07eb92d4332c202b5351e9b36044c88917b3/src/ovb/doubao_rpc.py#L1)

在本机，实体键盘的右 Alt 能唤起豆包。发送相同按键的 `SendInput` 和 `keybd_event` 则未能唤起，即使前台输入框确实收到了按下和松开。「全局唤起语音」让快捷键可以跨输入法生效。它不会改变 Windows 给模拟输入加上的标志。

## Remote Buddy 的发送方式

- 豆包使用 Microsoft 签名的 `usbip-win2` 主机控制器和 HIDMaestro 的公开 USB/IP 接口。虚拟键盘按原组合发送左右修饰键，会话结束时释放按住的键。单击切换模式也使用虚拟键盘。
- 微信、Chatterfly、Typeless、Wispr Flow、Windows 听写、自定义工具和普通按键映射使用 `SendInput`。Chatterfly 当前 Windows 客户端对模拟快捷键的响应需在转写向导中实测。VB-CABLE 通过 WASAPI 接收遥控器音频。
- Remote Buddy 依靠输入法的全局热键，保持当前输入法。USB/IP 路径使用 Windows 已信任的驱动签名。

## 设置与验收

1. 在豆包「语音输入」设置中，把「全局唤起语音」设为「持续模式」。如果有「自动检测」或「自动选择」麦克风的选项，可以先试用。也可以手动选择 `CABLE Output (VB-Audio Virtual Cable)`。
2. 让豆包「长按模式」的快捷键与 Remote Buddy 一致，包括左右修饰键。Buddy 显示的 `Ctrl+Shift+D` 对应左 Ctrl + 左 Shift + D。
3. 以管理员身份运行 Remote Buddy，选中豆包和「按住说话」。在转写验收中点击「准备并启用虚拟键盘」，再用遥控器测试。该操作可能安装或更新 Windows USB/IP 内核驱动。每次重新启动应用后需重新准备虚拟键盘。如需释放虚拟键盘，可在「权限与驱动」中点击「停用虚拟键盘」。停用后系统仍可保留已安装的驱动。

Windows 11 独立测试通过了右 Alt 和左 Ctrl + 左 Shift + D。两组键的低级钩子日志都没有 `LLKHF_INJECTED`，豆包语音条都在按下时出现并在松开后结束。测试比较了本机和当前用户的受信任根和发布者证书列表，安装前后无差异。

### 对应源码

- [HIDMaestro v2.3.0 源码和发布包](https://github.com/hifihedgehog/HIDMaestro/releases/tag/v2.3.0)
- [usbip-win2 0.9.8.1 驱动源码和发布包](https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1)
