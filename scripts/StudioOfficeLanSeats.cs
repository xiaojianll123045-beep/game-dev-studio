using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Godot;

public partial class StudioMultiplayer
{
    private void SendLanOfficeChallenge(ulong peer, long now)
    {
        var link = _officeLinks[peer];
        if (link.Ack == 0 || now < link.NextLanAttempt || SharedOffice is not { } view) return;
        link.NextLanAttempt = now + 2000;
        if (_officeSeats.TryGetValue(peer, out var firm)) {
            if (view.Desk.Companies.Any(company => company.Id == firm) && link.Ack == view.Clock.Revision &&
                OfficeSend(peer, new(OfficeWireKind.Seat, Id:view.Clock.Campaign, Value:firm)))
                link.NextLanAttempt = long.MaxValue;
            return;
        }
        if (link.LanOwner != null) return;
        link.LanChallenge ??= System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        OfficeSend(peer, new(OfficeWireKind.LanChallenge, Id:view.Clock.Campaign, Bytes:link.LanChallenge));
    }

    private byte[] LanOfficeProofData(string campaign, ulong peer, byte[] challenge) => Encoding.UTF8.GetBytes(
        FormattableString.Invariant($"studio-lan-office/1/{campaign}/{_room}/{peer}/{Convert.ToHexString(challenge)}"));

    private void AnswerLanOfficeChallenge(OfficePacket packet)
    {
        if (packet.Bytes is not { Length:32 } || SharedOffice is not { } view || packet.Id != view.Clock.Campaign) return;
        try {
            using var key = ReadLanOfficeKey(view.Clock.Campaign);
            var signature = key.SignData(LanOfficeProofData(packet.Id, LocalId, packet.Bytes), HashAlgorithmName.SHA256);
            OfficeSend(HostId, new(OfficeWireKind.LanProof, Id:packet.Id,
                Value:Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()), Bytes:signature));
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException) {
            GD.PushWarning("[Multiplayer career] Could not read LAN career credentials: " + error.Message);
            if (OfficeNotice != "save_failed") { OfficeNotice = "save_failed"; Changed?.Invoke(); }
        }
    }

    private static ECDsa ReadLanOfficeKey(string campaign)
    {
        string target = ProjectSettings.GlobalizePath($"user://lan-office-{campaign}.key");
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        try {
            if (!File.Exists(target)) {
                string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try {
                    using (var stream = new FileStream(temp, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.None)) {
                        stream.Write(key.ExportPkcs8PrivateKey());
                        stream.Flush(flushToDisk:true);
                    }
                    File.Move(temp, target);
                } catch (IOException) when (File.Exists(target)) { }
                finally { File.Delete(temp); }
            }
            using var input = File.OpenRead(target);
            if (input.Length is < 1 or > 512) throw new CryptographicException("Invalid LAN career key length.");
            byte[] bytes = new byte[input.Length];
            input.ReadExactly(bytes);
            key.ImportPkcs8PrivateKey(bytes, out int read);
            if (read != bytes.Length || key.KeySize != 256) throw new CryptographicException("Invalid LAN career key.");
            return key;
        } catch {
            key.Dispose();
            throw;
        }
    }

    private void ReceiveLanOfficeProof(GameManager game, ulong peer, OfficeLink link, OfficePacket packet)
    {
        if (game.OfficeLedger is not { } book || packet.Id != book.Campaign || link.LanChallenge is not { } challenge ||
            link.LanOwner != null || packet.Bytes is not { Length:64 } || packet.Value is not { Length:124 }) return;
        try {
            byte[] publicKey = Convert.FromBase64String(packet.Value);
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(publicKey, out int read);
            if (read != publicKey.Length || key.KeySize != 256 ||
                !key.VerifyData(LanOfficeProofData(book.Campaign, peer, challenge), packet.Bytes, HashAlgorithmName.SHA256)) return;
            link.LanOwner = Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo()));
            link.LanChallenge = null;
        } catch (Exception error) when (error is FormatException or CryptographicException or ArgumentException) { }
    }

    private void AssignLanOfficeSeats(GameManager game, long now)
    {
        var book = game.OfficeLedger;
        foreach (var peer in _lastSeen.Keys.ToArray()) {
            if (_match.Find(peer) is not { Connected:true } player || _officeSeats.ContainsKey(peer) ||
                !_officeLinks.TryGetValue(peer, out var link) || link.LanOwner == null || now < link.NextLanAttempt) continue;
            link.NextLanAttempt = now + 2000;
            var owned = book.Firms.Values.SingleOrDefault(f => f.LanOwner == link.LanOwner);
            string id = owned?.Id ?? RegisterOfficeFirm(game,peer,player.Name,null,link.LanOwner);
            if (id == null || _officeSeats.ContainsValue(id)) continue;
            _officeSeats.Add(peer,id);
            link.NextLanAttempt = 0;
            Changed?.Invoke();
        }
    }
}
