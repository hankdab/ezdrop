namespace Ezdrop;

// Consumed only on the UI thread. A batch can contain many files and a failed
// connection may produce several messages, but it has only one terminal sound.
sealed class TransferFeedback(Action<Cue> play)
{
    sealed record Receipt(string Title, long LastProgress);
    readonly Dictionary<string, Receipt> receipts = [];
    bool sending;
    public bool Receiving => receipts.Count > 0;

    public void Accepted(string id, string title, long now) => receipts.TryAdd(id, new Receipt(title, now));

    public string? Progress(string id, long now)
    {
        if (!receipts.TryGetValue(id, out var receipt)) return null;
        receipts[id] = receipt with { LastProgress = now };
        return receipt.Title;
    }

    public string? FinishReceive(string id, bool saved)
    {
        if (!receipts.Remove(id, out var receipt)) return null;
        play(saved ? Cue.Success : Cue.Failure);
        return receipt.Title;
    }

    public bool Expire(long now)
    {
        var expired = receipts.Where(p => now - p.Value.LastProgress > 130_000).Select(p => p.Key).ToArray();
        foreach (var id in expired) FinishReceive(id, false);
        return expired.Length > 0;
    }

    public void BeginSend() => sending = true;
    public void CancelSend() => sending = false;
    public void FinishSend(bool delivered)
    {
        if (!sending) return;
        sending = false;
        play(delivered ? Cue.Success : Cue.Failure);
    }

    public void Disconnected(bool intentional)
    {
        bool interrupted = sending || Receiving;
        sending = false;
        receipts.Clear();
        if (interrupted && !intentional) play(Cue.Failure);
    }
}
