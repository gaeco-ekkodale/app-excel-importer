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
using Confluent.Kafka;

/// <summary>
/// Kafka configuration of the producer and the projections. Only the broker address and the login differ
/// between environments; everything else - consumer groups, timeouts, message sizes, the topics - is fixed in
/// code or by the contract packages.
/// </summary>
public class KafkaOptions
{
    /// <summary>
    /// Name of the configuration section holding these options.
    /// </summary>
    public const string SectionName = "Kafka";

    /// <summary>
    /// Kafka broker address.
    /// </summary>
    [Required]
    public string Address { get; set; } = string.Empty;

    /// <summary>The variable with the service's Keycloak client id, set by the compose file.</summary>
    public const string ClientIdVariable = "KEYCLOAK_CLIENT_ID";

    /// <summary>The variable with the client's secret, set by the compose file.</summary>
    public const string ClientSecretVariable = "KEYCLOAK_CLIENT_SECRET";

    /// <summary>
    /// The service's Keycloak client, which it logs in to the broker with, from
    /// <see cref="ClientIdVariable"/>. The broker lets the service use only the consumer groups
    /// starting with this id. Required: the broker accepts only logged-in apps.
    /// </summary>
    [Required(ErrorMessage = ClientIdVariable + " is missing: the service's Keycloak client, set by the compose file.")]
    public string? ClientId { get; set; }

    /// <summary>The secret of <see cref="ClientId"/>, from <see cref="ClientSecretVariable"/>.</summary>
    [Required(ErrorMessage = ClientSecretVariable + " is missing: the secret of the service's Keycloak client, set by the compose file.")]
    public string? ClientSecret { get; set; }

    /// <summary>Takes the client from <see cref="ClientIdVariable"/> and <see cref="ClientSecretVariable"/>.</summary>
    public KafkaOptions WithClient(IConfiguration configuration)
    {
        ClientId = configuration[ClientIdVariable];
        ClientSecret = configuration[ClientSecretVariable];
        return this;
    }

    /// <summary>The Keycloak token endpoint: <c>&lt;keycloak&gt;/realms/&lt;realm&gt;/protocol/openid-connect/token</c>.</summary>
    [Required]
    public string? TokenEndpoint { get; set; }

    /// <summary>A consumer group of the service: the client id, a dot and the name.</summary>
    public string ConsumerGroup(string name) => $"{ClientId}.{name}";

    /// <summary>A transactional id of the service: the client id, a dot and the purpose.</summary>
    public string TransactionalId(string purpose) => $"{ClientId}.{purpose}";

    /// <summary>
    /// Adds the login to the broker: an access token of the client's service account with the
    /// scope "kafka". Without a client id nothing is added (e.g. a test broker without login).
    /// </summary>
    public void ApplyLogin(ClientConfig config)
    {
        if (string.IsNullOrEmpty(ClientId))
            return;

        config.SecurityProtocol = SecurityProtocol.SaslPlaintext;
        config.SaslMechanism = SaslMechanism.OAuthBearer;
        config.SaslOauthbearerMethod = SaslOauthbearerMethod.Oidc;
        config.SaslOauthbearerTokenEndpointUrl = TokenEndpoint;
        config.SaslOauthbearerClientId = ClientId;
        config.SaslOauthbearerClientSecret = ClientSecret;
        config.SaslOauthbearerScope = "kafka";
    }

    /// <summary>
    /// Maximum message size in bytes for the producer. Matches the broker's <c>message.max.bytes</c>.
    /// </summary>
    public const int MessageMaxBytes = 52428800;
}
