using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;

namespace DataEngineering.Application.Security;

public sealed class SamlException(string message) : Exception(message);

/// <summary>What a SAML response must match: the identity provider, its signing certificates, and this service provider.</summary>
public sealed record SamlCheck(string IdpEntityId, IReadOnlyList<X509Certificate2> Certificates, string SpEntityId, string AcsUrl, string? ExpectedRequestId,
    bool AllowSha1 = false, TimeSpan? ClockSkew = null);

public sealed record SamlIdentity(string NameId, string AssertionId, DateTimeOffset NotOnOrAfter, IReadOnlyDictionary<string, IReadOnlyList<string>> Attributes)
{
    public string First(params string[] names) => names.Select(n => Attributes.TryGetValue(n, out var v) ? v.FirstOrDefault() : null).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";
    public IReadOnlyList<string> All(string name) => Attributes.TryGetValue(name, out var v) ? v : [];
}

/// <summary>
/// SAML 2.0 Web Browser SSO as a service provider: AuthnRequest by HTTP-Redirect, Response by HTTP-POST. A response is
/// accepted only when an XML signature from a configured certificate covers the assertion that is read (the Response's
/// own signature, or the Assertion's), the signed element is the only one with its ID (no signature wrapping), the
/// audience, recipient, destination, issuer and request ID match, and the times are current. DTDs and SHA-1 are refused.
/// Encrypted assertions are not supported (the response travels over TLS).
/// </summary>
public static class SamlProtocol
{
    public const string Protocol = "urn:oasis:names:tc:SAML:2.0:protocol", Assertion = "urn:oasis:names:tc:SAML:2.0:assertion";

    /// <summary>The redirect to the identity provider; returns the request ID to check the response against.</summary>
    public static string NewRequestId() => "_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    public static (string RequestId, string Url) AuthnRequest(string idpSsoUrl, string spEntityId, string acsUrl, string relayState, DateTimeOffset now, string? requestId = null)
    {
        var id = requestId ?? NewRequestId();
        var xml = $"""<samlp:AuthnRequest xmlns:samlp="{Protocol}" xmlns:saml="{Assertion}" ID="{id}" Version="2.0" IssueInstant="{now.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}" Destination="{Esc(idpSsoUrl)}" AssertionConsumerServiceURL="{Esc(acsUrl)}" ProtocolBinding="urn:oasis:names:tc:SAML:2.0:bindings:HTTP-POST"><saml:Issuer>{Esc(spEntityId)}</saml:Issuer><samlp:NameIDPolicy AllowCreate="true" /></samlp:AuthnRequest>""";
        using var ms = new MemoryStream();
        using (var deflate = new DeflateStream(ms, CompressionLevel.Optimal, true)) deflate.Write(Encoding.UTF8.GetBytes(xml));
        var request = Uri.EscapeDataString(Convert.ToBase64String(ms.ToArray()));
        return (id, $"{idpSsoUrl}{(idpSsoUrl.Contains('?') ? "&" : "?")}SAMLRequest={request}&RelayState={Uri.EscapeDataString(relayState)}");
    }

    public static string Metadata(string spEntityId, string acsUrl) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <md:EntityDescriptor xmlns:md="urn:oasis:names:tc:SAML:2.0:metadata" entityID="{Esc(spEntityId)}">
          <md:SPSSODescriptor AuthnRequestsSigned="false" WantAssertionsSigned="true" protocolSupportEnumeration="{Protocol}">
            <md:NameIDFormat>urn:oasis:names:tc:SAML:1.1:nameid-format:emailAddress</md:NameIDFormat>
            <md:NameIDFormat>urn:oasis:names:tc:SAML:2.0:nameid-format:persistent</md:NameIDFormat>
            <md:AssertionConsumerService Binding="urn:oasis:names:tc:SAML:2.0:bindings:HTTP-POST" Location="{Esc(acsUrl)}" index="0" isDefault="true" />
          </md:SPSSODescriptor>
        </md:EntityDescriptor>
        """;

    static string Esc(string s) => System.Security.SecurityElement.Escape(s);

    /// <summary>Certificates from configuration: base64 DER or PEM, several separated by blank lines or semicolons (certificate rollover).</summary>
    public static List<X509Certificate2> Certificates(string text)
    {
        var list = new List<X509Certificate2>();
        foreach (var block in System.Text.RegularExpressions.Regex.Split(text.Trim(), @"(?=-----BEGIN CERTIFICATE-----)|;|\n\s*\n").Select(b => b.Trim()).Where(b => b.Length > 0))
        {
            var b64 = System.Text.RegularExpressions.Regex.Replace(block.Replace("-----BEGIN CERTIFICATE-----", "").Replace("-----END CERTIFICATE-----", ""), @"\s", "");
            try { list.Add(new X509Certificate2(Convert.FromBase64String(b64))); }
            catch (Exception ex) when (ex is FormatException or CryptographicException) { throw new SamlException("The identity provider certificate could not be read; paste it as base64 or PEM."); }
        }
        return list.Count > 0 ? list : throw new SamlException("Configure the identity provider's signing certificate.");
    }

    public static SamlIdentity Validate(string samlResponse, SamlCheck check, DateTimeOffset now)
    {
        var skew = check.ClockSkew ?? TimeSpan.FromMinutes(3);
        XmlDocument doc;
        try
        {
            var bytes = Convert.FromBase64String(samlResponse);
            doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
            using var reader = XmlReader.Create(new MemoryStream(bytes), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2_000_000 });
            doc.Load(reader);
        }
        catch (Exception ex) when (ex is FormatException or XmlException) { throw new SamlException("The SAML response is not valid base64 XML."); }

        var ns = new XmlNamespaceManager(doc.NameTable);
        ns.AddNamespace("samlp", Protocol); ns.AddNamespace("saml", Assertion); ns.AddNamespace("ds", SignedXml.XmlDsigNamespaceUrl);
        var response = doc.DocumentElement;
        if (response is null || response.LocalName != "Response" || response.NamespaceURI != Protocol) throw new SamlException("This is not a SAML Response.");
        var status = response.SelectSingleNode("samlp:Status/samlp:StatusCode/@Value", ns)?.Value;
        if (status != "urn:oasis:names:tc:SAML:2.0:status:Success")
        {
            var msg = response.SelectSingleNode("samlp:Status/samlp:StatusMessage", ns)?.InnerText;
            throw new SamlException($"The identity provider did not sign you in ({status?.Split(':').Last() ?? "no status"}{(msg is { Length: > 0 } ? ": " + msg : "")}).");
        }
        if (doc.SelectNodes("//saml:EncryptedAssertion", ns)!.Count > 0) throw new SamlException("Encrypted assertions are not supported; turn assertion encryption off for Daxora ETL in the identity provider.");
        var assertions = doc.SelectNodes("//saml:Assertion", ns)!;
        if (assertions.Count != 1) throw new SamlException("The SAML response must carry exactly one assertion.");
        var assertion = (XmlElement)assertions[0]!;
        if (assertion.ParentNode != response) throw new SamlException("The assertion is not where SAML puts it.");

        // A signature on the Response or on the Assertion, made with a configured certificate, covering that very element.
        var signedResponse = Verified(doc, response, check);
        var signedAssertion = Verified(doc, assertion, check);
        if (!signedResponse && !signedAssertion) throw new SamlException("The SAML response is not signed by the configured identity provider certificate.");

        if (response.GetAttribute("Destination") is { Length: > 0 } dest && !Same(dest, check.AcsUrl)) throw new SamlException("The SAML response was sent to another address.");
        var respIssuer = response.SelectSingleNode("saml:Issuer", ns)?.InnerText.Trim();
        var issuer = assertion.SelectSingleNode("saml:Issuer", ns)?.InnerText.Trim();
        if (issuer != check.IdpEntityId || respIssuer is not null && respIssuer != check.IdpEntityId) throw new SamlException("The SAML response comes from another identity provider.");
        if (check.ExpectedRequestId is { } rid && response.GetAttribute("InResponseTo") is { Length: > 0 } irt && irt != rid) throw new SamlException("The SAML response answers another sign-in request.");

        var conditions = assertion.SelectSingleNode("saml:Conditions", ns) as XmlElement;
        if (conditions is null) throw new SamlException("The assertion has no conditions.");
        if (Time(conditions, "NotBefore") is { } nb && now + skew < nb) throw new SamlException("The assertion is not valid yet (check the clocks).");
        if (Time(conditions, "NotOnOrAfter") is { } na && now - skew >= na) throw new SamlException("The assertion has expired.");
        var audiences = conditions.SelectNodes("saml:AudienceRestriction/saml:Audience", ns)!.Cast<XmlNode>().Select(a => a.InnerText.Trim()).ToList();
        if (!audiences.Contains(check.SpEntityId)) throw new SamlException($"The assertion is for another application (audience {string.Join(", ", audiences)}; Daxora ETL is {check.SpEntityId}).");

        var bearer = assertion.SelectNodes("saml:Subject/saml:SubjectConfirmation[@Method='urn:oasis:names:tc:SAML:2.0:cm:bearer']/saml:SubjectConfirmationData", ns)!.Cast<XmlElement>().ToList();
        if (bearer.Count == 0) throw new SamlException("The assertion has no bearer confirmation.");
        var confirmed = bearer.FirstOrDefault(b => Same(b.GetAttribute("Recipient"), check.AcsUrl)
            && (Time(b, "NotOnOrAfter") is not { } bna || now - skew < bna)
            && (check.ExpectedRequestId is null || b.GetAttribute("InResponseTo") is not { Length: > 0 } bi || bi == check.ExpectedRequestId));
        if (confirmed is null) throw new SamlException("The assertion's confirmation does not match this sign-in (recipient, time or request).");
        if (check.ExpectedRequestId is not null && confirmed.GetAttribute("InResponseTo") is not { Length: > 0 } && response.GetAttribute("InResponseTo") is not { Length: > 0 })
            throw new SamlException("The SAML response is not an answer to Daxora ETL's request (sign-ins started at the identity provider are not accepted).");

        var nameId = assertion.SelectSingleNode("saml:Subject/saml:NameID", ns)?.InnerText.Trim() ?? "";
        var attrs = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (XmlElement a in assertion.SelectNodes("saml:AttributeStatement/saml:Attribute", ns)!)
        {
            var values = a.SelectNodes("saml:AttributeValue", ns)!.Cast<XmlNode>().Select(v => v.InnerText.Trim()).Where(v => v.Length > 0).ToList();
            foreach (var key in new[] { a.GetAttribute("Name"), a.GetAttribute("FriendlyName") }.Where(k => k.Length > 0))
                attrs[key] = attrs.TryGetValue(key, out var existing) ? [.. existing, .. values] : values;
        }
        var expires = Time(conditions, "NotOnOrAfter") ?? now.AddMinutes(10);
        return new(nameId, assertion.GetAttribute("ID"), expires, attrs);
    }

    static bool Same(string a, string b) => string.Equals(a.TrimEnd('/'), b.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    static DateTimeOffset? Time(XmlElement e, string attr) =>
        e.GetAttribute(attr) is { Length: > 0 } v && DateTimeOffset.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? t : null;

    /// <summary>True when the element carries its own enveloped signature, valid for one of the certificates, over exactly this element.</summary>
    static bool Verified(XmlDocument doc, XmlElement element, SamlCheck check)
    {
        var sigs = element.ChildNodes.OfType<XmlElement>().Where(e => e.LocalName == "Signature" && e.NamespaceURI == SignedXml.XmlDsigNamespaceUrl).ToList();
        if (sigs.Count == 0) return false;
        if (sigs.Count > 1) throw new SamlException("An element carries more than one signature.");
        var id = element.GetAttribute("ID");
        if (id.Length == 0) throw new SamlException("A signed element has no ID.");
        // One element per ID in the whole document: otherwise a signed copy could hide behind a forged one.
        var sameId = doc.SelectNodes($"//*[@ID='{id.Replace("'", "")}']")!.Count;
        if (sameId != 1) throw new SamlException("The SAML response has duplicate IDs.");
        var signed = new IdSignedXml(element);
        signed.LoadXml(sigs[0]);
        if (signed.SignedInfo!.References.Count != 1 || ((Reference)signed.SignedInfo.References[0]!).Uri != "#" + id)
            throw new SamlException("The signature does not cover the element it is attached to.");
        var alg = signed.SignedInfo.SignatureMethod;
        var digest = ((Reference)signed.SignedInfo.References[0]!).DigestMethod;
        if (!check.AllowSha1 && (alg.Contains("sha1", StringComparison.OrdinalIgnoreCase) || digest.Contains("sha1", StringComparison.OrdinalIgnoreCase)))
            throw new SamlException("The identity provider signs with SHA-1; set it to SHA-256.");
        foreach (var cert in check.Certificates)
            if (signed.CheckSignature(cert, verifySignatureOnly: true)) return true;
        throw new SamlException("The SAML signature does not match the configured identity provider certificate.");
    }

    /// <summary>SAML uses "ID" attributes; this resolves them only within the signed element.</summary>
    private sealed class IdSignedXml(XmlElement element) : SignedXml(element)
    {
        public override XmlElement? GetIdElement(XmlDocument? document, string idValue) =>
            element.GetAttribute("ID") == idValue ? element : null;
    }
}
