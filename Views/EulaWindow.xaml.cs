using System.Windows;
using ApiCargo.Resources;

namespace ApiCargo.Views;

public partial class EulaWindow : Window
{
    public bool UserAccepted { get; private set; }

    public EulaWindow()
    {
        InitializeComponent();
        TxtEula.Text = LocalizedStrings.Instance.IsEnglish ? GetEulaTextEn() : GetEulaTextZh();
    }

    private void ChkAgree_OnChanged(object sender, RoutedEventArgs e)
    {
        BtnAccept.IsEnabled = ChkAgree.IsChecked == true;
    }

    private void BtnAccept_OnClick(object sender, RoutedEventArgs e)
    {
        if (ChkAgree.IsChecked != true) return;
        UserAccepted = true;
        DialogResult = true;
        Close();
    }

    private void BtnExit_OnClick(object sender, RoutedEventArgs e)
    {
        UserAccepted = false;
        DialogResult = false;
        Close();
    }

    private static string GetEulaTextZh()
    {
        return """
            ApiCargo 最终用户许可协议 (EULA)

            重要提示：在安装或使用本软件之前，请仔细阅读本许可协议。点击"同意"或安装本软件，即表示您接受本协议的所有条款。如果您不同意，请勿安装或使用本软件。

            1. 许可授予
            您获得使用本软件的权利。

            2. 软件性质声明
            2.1 本软件是一款技术工具，仅提供API路由、请求转发、用量统计等技术功能。
            2.2 本软件不提供任何AI生成服务、内容生成服务或数据处理服务。
            2.3 本软件不包含用户实名认证、内容安全审核、数据合规审查等功能。

            3. 用户责任
            3.1 您应自行确保使用本软件的行为符合所在国家/地区的法律法规。
            3.2 如您将本软件用于向第三方提供AI服务，您应自行完成必要的行政备案与审批。
            3.3 您应自行建立用户管理机制、内容审核机制，并承担相应的合规义务。
            3.4 因您未履行合规义务导致的任何损失（包括但不限于行政处罚、民事赔偿），由您自行承担。

            4. 知识产权
            本软件及相关文档的著作权、商标权、专利权等知识产权均归软件作者所有。本许可不构成任何权利的转让。
            4.1 本软件可能包含依各自授权条款授权的第三方组件，其权利与义务依该等条款为准。

            5. 免责声明
            5.1 本软件按"现状"提供，不作任何明示或暗示的担保。
            5.2 软件作者不对软件的性能、可靠性、适用性作任何承诺。
            5.3 因使用本软件导致的任何直接或间接损失，软件作者不承担赔偿责任，但法律法规另有规定的除外。

            6. 隐私与数据
            6.1 本软件为本地运行工具，不收集、不上传用户的任何数据。
            6.2 用户配置的API Key等敏感信息存储于本地，由用户自行负责保管。
            6.3 软件作者无法访问、无法获取用户的任何配置信息或使用数据。

            7. 禁止行为
            您不得：
            - 移除或修改软件中的版权声明
            - 将本软件用于非法目的

            8. 协议终止
            如您违反本协议的任何条款，本许可将自动终止。您应立即停止使用并销毁本软件的所有副本。

            9. 适用法律
            本协议受中华人民共和国法律管辖。因本协议产生的争议，双方应友好协商解决；协商不成的，提交软件作者所在地有管辖权的人民法院诉讼解决。

            10. 其他
            10.1 本协议构成双方就本软件使用事宜的完整协议。
            10.2 如本协议任何条款被认定为无效，不影响其他条款的效力。
            10.3 软件作者保留随时修改本协议的权利，修改后的协议将在软件更新时公布。

            生效日期：2026年3月
            """;
    }

    private static string GetEulaTextEn()
    {
        return """
            ApiCargo End User License Agreement (EULA)

            Important: Please read this agreement before installing or using the software. By clicking "Accept" or installing the software, you agree to all terms. If you do not agree, do not install or use the software.

            1. License Grant
            You are granted the right to use this software.

            2. Nature of the Software
            2.1 This software is a technical tool providing API routing, request forwarding, usage statistics, and similar features only.
            2.2 It does not provide any AI generation, content generation, or data processing services.
            2.3 It does not include user authentication, content moderation, or compliance review.

            3. Your Responsibilities
            3.1 You must ensure your use complies with applicable laws in your country/region.
            3.2 If you use this software to provide AI services to third parties, you are responsible for any required filings and approvals.
            3.3 You must implement user management and content moderation as needed and meet applicable compliance obligations.
            3.4 You bear all losses (including fines and civil liability) arising from failure to comply.

            4. Intellectual Property
            Copyright, trademark, patent and other rights in the software and documentation belong to the author. This license does not transfer any rights.
            4.1 The software may include third-party components licensed under their respective terms; rights and obligations for those components are governed by those terms.

            5. Disclaimer
            5.1 The software is provided "as is" without warranty of any kind.
            5.2 The author makes no guarantees regarding performance, reliability, or fitness for purpose.
            5.3 The author is not liable for any direct or indirect damages from use, except where required by law.

            6. Privacy and Data
            6.1 The software runs locally and does not collect or upload any user data.
            6.2 API keys and other sensitive data are stored locally at your responsibility.
            6.3 The author cannot access or obtain any of your configuration or usage data.

            7. Prohibited Uses
            You may not:
            - Remove or alter copyright notices
            - Use the software for illegal purposes

            8. Termination
            If you breach any term, this license terminates automatically. You must stop using and destroy all copies of the software.

            9. Governing Law
            This agreement is governed by the laws of the People's Republic of China. Disputes shall be resolved by negotiation; failing that, by the courts with jurisdiction at the author's location.

            10. Other
            10.1 This agreement is the entire agreement between you and the author regarding the software.
            10.2 If any term is held invalid, the rest remains in effect.
            10.3 The author may modify this agreement at any time; updated terms will be published with software updates.

            Effective: March 2026
            """;
    }
}
