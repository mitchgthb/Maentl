using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Maentl.Tests.Integration;

/// <summary>
/// What a browser and a security key do together, in a few lines: makes an ES256 key pair, registers it
/// and signs challenges (WebAuthn level 3, attestation "none"). The properties let a test lie.
/// </summary>
internal sealed class SoftwarePasskey
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly byte[] _id = RandomNumberGenerator.GetBytes(32);
    private byte[] _user = [];

    public string Origin { get; set; } = "https://localhost";
    public string Domain { get; set; } = "localhost";
    public bool ChecksWhoHoldsIt { get; set; } = true;
    public uint Counter { get; set; }

    /// <summary>navigator.credentials.create()</summary>
    public object Create(JsonElement options)
    {
        _user = Base64Url.DecodeFromChars(options.GetProperty("user").GetProperty("id").GetString());
        var p = _key.ExportParameters(false).Q;
        // COSE key: {1: 2 (EC2), 3: -7 (ES256), -1: 1 (P-256), -2: x, -3: y}
        byte[] cose = [0xA5, 0x01, 0x02, 0x03, 0x26, 0x20, 0x01, 0x21, 0x58, 0x20, .. p.X!, 0x22, 0x58, 0x20, .. p.Y!];
        byte[] data = [.. AuthenticatorData(0x40), .. new byte[16], 0, (byte)_id.Length, .. _id, .. cose];
        // {"fmt": "none", "attStmt": {}, "authData": bytes}
        byte[] attestation = [0xA3, 0x63, .. "fmt"u8, 0x64, .. "none"u8, 0x67, .. "attStmt"u8, 0xA0, 0x68, .. "authData"u8, 0x58, (byte)data.Length, .. data];
        return Credential(new
        {
            clientDataJSON = Encode(ClientData("webauthn.create", options)),
            attestationObject = Encode(attestation),
            transports = new[] { "internal" },
        });
    }

    /// <summary>navigator.credentials.get()</summary>
    public object Get(JsonElement options)
    {
        Counter++;
        var client = ClientData("webauthn.get", options);
        var data = AuthenticatorData(0);
        return Credential(new
        {
            clientDataJSON = Encode(client),
            authenticatorData = Encode(data),
            signature = Encode(_key.SignData([.. data, .. SHA256.HashData(client)], HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)),
            userHandle = Encode(_user),
        });
    }

    private object Credential(object response) =>
        new { id = Encode(_id), rawId = Encode(_id), type = "public-key", clientExtensionResults = new { }, authenticatorAttachment = "platform", response };

    private byte[] ClientData(string type, JsonElement options) =>
        JsonSerializer.SerializeToUtf8Bytes(new { type, challenge = options.GetProperty("challenge").GetString(), origin = Origin, crossOrigin = false });

    private byte[] AuthenticatorData(byte flags)
    {
        var data = new byte[37];
        SHA256.HashData(Encoding.UTF8.GetBytes(Domain)).CopyTo(data, 0);
        data[32] = (byte)(flags | 0x01 | (ChecksWhoHoldsIt ? 0x04 : 0));
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(33), Counter);
        return data;
    }

    private static string Encode(byte[] bytes) => Base64Url.EncodeToString(bytes);
}
