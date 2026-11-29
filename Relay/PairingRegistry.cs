using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace HololensHermes.Relay;

public sealed record PairingTicket(Guid PairingId, string BotUsername, string Code, DateTimeOffset ExpiresAt);
public sealed record PairingStatus(Guid PairingId, string Status);
public sealed record PairedSession(Guid PairingId, long ChatId);

/// <summary>Single-device, in-memory pairing state; bot updates must come from the Telegram API.</summary>
public sealed class PairingRegistry
{
    private sealed class AttemptWindow
    {
        public DateTimeOffset Started;
        public int Count;
    }

    private readonly object _sync = new();
    private readonly string _botUsername;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Dictionary<long, AttemptWindow> _attempts = new();
    private Guid _id;
    private byte[] _codeHash;
    private DateTimeOffset _expiry;
    private string _status;
    private long? _chatId;

    public PairingRegistry(string botUsername, Func<DateTimeOffset> clock = null)
    {
        if (!IsValidUsername(botUsername)) throw new ArgumentException("A valid Telegram bot username is required.", nameof(botUsername));
        _botUsername = botUsername;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public PairingTicket Create()
    {
        var code = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var hash = SHA256.HashData(Encoding.ASCII.GetBytes(code));
        lock (_sync)
        {
            _id = Guid.NewGuid();
            _expiry = _clock().AddMinutes(5);
            _codeHash = hash;
            _status = "pending";
            _chatId = null;
            return new PairingTicket(_id, _botUsername, code, _expiry);
        }
    }

    public PairingStatus GetStatus(Guid id)
    {
        lock (_sync)
        {
            if (id == Guid.Empty || id != _id) return null;
            ExpireIfNecessary();
            return new PairingStatus(_id, _status);
        }
    }

    public long? ChatId
    {
        get { lock (_sync) return _chatId; }
    }

    public PairedSession CurrentSession
    {
        get { lock (_sync) return _chatId.HasValue ? new PairedSession(_id, _chatId.Value) : null; }
    }

    internal bool TryWithCurrentSession(PairedSession session, Action action)
    {
        lock (_sync)
        {
            if (!_chatId.HasValue || _id != session.PairingId || _chatId.Value != session.ChatId) return false;
            action();
            return true;
        }
    }

    public bool TryClaim(string code, long chatId, long senderId, bool isPrivateChat)
    {
        if (!isPrivateChat || chatId <= 0 || senderId != chatId || !IsValidCode(code)) return false;
        lock (_sync)
        {
            var now = _clock();
            ExpireIfNecessary();
            if (_status != "pending" || !AllowAttempt(senderId, now)) return false;
            var candidate = SHA256.HashData(Encoding.ASCII.GetBytes(code));
            if (!CryptographicOperations.FixedTimeEquals(candidate, _codeHash)) return false;
            _chatId = chatId;
            _codeHash = null;
            _status = "paired";
            return true;
        }
    }

    private void ExpireIfNecessary()
    {
        if (_status == "pending" && _clock() >= _expiry)
        {
            _status = "expired";
            _codeHash = null;
        }
    }

    private bool AllowAttempt(long senderId, DateTimeOffset now)
    {
        if (!_attempts.TryGetValue(senderId, out var window))
        {
            if (_attempts.Count >= 256)
            {
                var stale = new List<long>();
                foreach (var item in _attempts)
                    if (now - item.Value.Started >= TimeSpan.FromMinutes(1)) stale.Add(item.Key);
                foreach (var id in stale) _attempts.Remove(id);
                if (_attempts.Count >= 256) return false;
            }
            _attempts[senderId] = window = new AttemptWindow { Started = now };
        }
        if (now - window.Started >= TimeSpan.FromMinutes(1))
        {
            window.Started = now;
            window.Count = 0;
        }
        return ++window.Count <= 5;
    }

    private static bool IsValidUsername(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length < 5 || value.Length > 32 ||
            !value.EndsWith("bot", StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var c in value)
            if (!IsAsciiLetterOrDigit(c) && c != '_') return false;
        return true;
    }

    private static bool IsValidCode(string value)
    {
        if (value == null || value.Length != 43) return false;
        foreach (var c in value)
            if (!IsAsciiLetterOrDigit(c) && c != '_' && c != '-') return false;
        return true;
    }

    private static bool IsAsciiLetterOrDigit(char c) =>
        (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
}
