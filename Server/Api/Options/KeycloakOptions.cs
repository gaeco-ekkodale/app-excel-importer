// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Options;

using System.ComponentModel.DataAnnotations;

/// <summary>
/// Connection settings for the Keycloak realm that issues the bearer tokens the API validates.
/// The importer is not an OIDC client itself - it only verifies the tokens the microfrontend
/// already holds, so a server URL and a realm are all it needs.
/// </summary>
public class KeycloakOptions
{
    /// <summary>
    /// Name of the configuration section holding these options.
    /// </summary>
    public const string SectionName = "Keycloak";

    /// <summary>
    /// Base URL of the Keycloak server. A trailing slash is dropped when the realm URL is built.
    /// </summary>
    [Required]
    public string ServerUrl { get; set; } = string.Empty;

    /// <summary>
    /// Realm the tokens are issued by.
    /// </summary>
    [Required]
    public string Realm { get; set; } = string.Empty;

    /// <summary>
    /// The service's Keycloak client, from <see cref="KafkaOptions.ClientIdVariable"/>; a token must
    /// name it (or <see cref="Audience"/>) in <c>aud</c>.
    /// </summary>
    [Required(ErrorMessage = KafkaOptions.ClientIdVariable + " is missing: the service's Keycloak client, set by the compose file.")]
    public string? ClientId { get; set; }

    /// <summary>
    /// The audience an access token must name in its <c>aud</c> claim (<c>Keycloak:Audience</c>).
    /// Empty: <see cref="ClientId"/>.
    /// </summary>
    public string? Audience
    {
        get => string.IsNullOrEmpty(_audience) ? ClientId : _audience;
        set => _audience = value;
    }

    private string? _audience;

    /// <summary>
    /// URL of the realm, which is both the token issuer and the authority whose signing keys are
    /// fetched from its discovery document.
    /// </summary>
    /// <remarks>
    /// Has to match the token's issuer exactly, so <c>https://host/</c> must not turn into
    /// <c>https://host//realms/...</c> and reject every token.
    /// </remarks>
    public string RealmUrl => $"{ServerUrl.TrimEnd('/')}/realms/{Realm}";
}
