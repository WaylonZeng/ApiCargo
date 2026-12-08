namespace ApiCargo.Services;

public sealed class LockStateService : ILockStateService
{
    public bool IsLocked { get; private set; }

    public event EventHandler? LockStateChanged;

    public void SetLocked(bool locked)
    {
        if (IsLocked == locked)
            return;

        IsLocked = locked;
        LockStateChanged?.Invoke(this, EventArgs.Empty);
    }
}
