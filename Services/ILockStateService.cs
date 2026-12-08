namespace ApiCargo.Services;

public interface ILockStateService
{
    bool IsLocked { get; }

    event EventHandler? LockStateChanged;

    void SetLocked(bool locked);
}
