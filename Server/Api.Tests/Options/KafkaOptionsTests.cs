// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Api.Messaging;
using Gaeco.ExcelImporter.Api.Options;
using Microsoft.Extensions.Configuration;

namespace Gaeco.ExcelImporter.Api.Tests.Options;

public class KafkaOptionsTests
{
    // The address comes from the environment (Kafka__Address).
    [Fact]
    public void Binding_TakesAddress()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Kafka:Address"] = "broker:29092",
            })
            .Build();

        var options = configuration.GetSection(KafkaOptions.SectionName).Get<KafkaOptions>()!;

        Assert.Equal("broker:29092", options.Address);
    }

    // The client comes from KEYCLOAK_CLIENT_ID and KEYCLOAK_CLIENT_SECRET, which the AppOrchestrator sets.
    [Fact]
    public void WithClient_TakesTheClientFromTheTwoVariables()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Kafka:Address"] = "broker:29092",
                ["KEYCLOAK_CLIENT_ID"] = "app-excel-importer",
                ["KEYCLOAK_CLIENT_SECRET"] = "secret",
            })
            .Build();

        var options = configuration.GetSection(KafkaOptions.SectionName).Get<KafkaOptions>()!.WithClient(configuration);

        Assert.Equal(("app-excel-importer", "secret"), (options.ClientId, options.ClientSecret));
    }

    // Without the client the service does not start, and the message names the variable.
    [Fact]
    public void Validation_NamesTheMissingVariable()
    {
        var options = new KafkaOptions { Address = "broker:29092", TokenEndpoint = "http://keycloak/token" }
            .WithClient(new ConfigurationBuilder().Build());
        var results = new List<System.ComponentModel.DataAnnotations.ValidationResult>();

        System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
            options, new System.ComponentModel.DataAnnotations.ValidationContext(options), results, validateAllProperties: true);

        Assert.Equal(["KEYCLOAK_CLIENT_ID is missing", "KEYCLOAK_CLIENT_SECRET is missing"],
            results.Select(r => r.ErrorMessage![..r.ErrorMessage!.IndexOf(':')]).Order());
    }

    // Address and login are required: the broker accepts only logged-in apps.
    [Fact]
    public void Validation_RequiresTheAddressAndTheLogin()
    {
        static KafkaOptions Valid() => new()
        {
            Address = "broker:29092", ClientId = "app-excel-importer", ClientSecret = "secret", TokenEndpoint = "http://keycloak/token",
        };
        static bool IsValid(KafkaOptions options) =>
            System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
                options, new System.ComponentModel.DataAnnotations.ValidationContext(options), null, validateAllProperties: true);

        Assert.True(IsValid(Valid()));
        var withoutSecret = Valid();
        withoutSecret.ClientSecret = null;
        Assert.False(IsValid(withoutSecret));
        var withoutClient = Valid();
        withoutClient.ClientId = "";
        Assert.False(IsValid(withoutClient));
    }

    // The broker takes the access token of the client's service account; the scope "kafka" adds the
    // audience the broker requires.
    [Fact]
    public void ApplyLogin_LogsInWithTheClientsServiceAccount()
    {
        var options = new KafkaOptions
        {
            Address = "broker:29092", ClientId = "app-excel-importer", ClientSecret = "secret", TokenEndpoint = "http://keycloak/token",
        };
        var config = new Confluent.Kafka.ProducerConfig();

        options.ApplyLogin(config);

        Assert.Equal(Confluent.Kafka.SecurityProtocol.SaslPlaintext, config.SecurityProtocol);
        Assert.Equal(Confluent.Kafka.SaslMechanism.OAuthBearer, config.SaslMechanism);
        Assert.Equal(Confluent.Kafka.SaslOauthbearerMethod.Oidc, config.SaslOauthbearerMethod);
        Assert.Equal(("app-excel-importer", "secret", "http://keycloak/token", "kafka"),
            (config.SaslOauthbearerClientId, config.SaslOauthbearerClientSecret, config.SaslOauthbearerTokenEndpointUrl, config.SaslOauthbearerScope));
    }

    // Without a client id (a test broker without login) nothing is added.
    [Fact]
    public void ApplyLogin_WithoutClientId_AddsNothing()
    {
        var config = new Confluent.Kafka.ProducerConfig();

        new KafkaOptions { Address = "broker:29092" }.ApplyLogin(config);

        Assert.Null(config.SecurityProtocol);
    }

    // The broker lets an app use only the consumer groups that start with its client id and a dot.
    [Fact]
    public void ConsumerGroup_StartsWithTheClientId()
    {
        Assert.Equal("app-excel-importer.guideline", new KafkaOptions { ClientId = "app-excel-importer" }.ConsumerGroup("guideline"));
    }

    // The broker lets an app use only the transactional ids that start with its client id and a dot.
    [Fact]
    public void TransactionalId_StartsWithTheClientId()
    {
        Assert.Equal("app-excel-importer.import", new KafkaOptions { ClientId = "app-excel-importer" }.TransactionalId("import"));
    }
}
