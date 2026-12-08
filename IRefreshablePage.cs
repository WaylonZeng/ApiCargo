namespace ApiCargo;

/// <summary>
/// 支持定时刷新数据的页面，MainWindow 会定期调用 Refresh 以实现数值实时更新。
/// </summary>
public interface IRefreshablePage
{
    void Refresh();
}
