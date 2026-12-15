// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Api.Extensions.ServiceExtensions;
using Gaeco.ExcelImporter.Api.Options;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;

namespace Gaeco.ExcelImporter.Api.Tests.Options;

public class KeycloakOptionsTests
{
    // The realm URL is the issuer every token is checked against, so a doubled slash would reject
    // them all.
    [Theory]
    [InlineData("https://keycloak.example.com")]
    [InlineData("https://keycloak.example.com/")]
    public void RealmUrl_JoinsServerUrlAndRealmWithOneSlash(string serverUrl)
    {
        var options = new KeycloakOptions { ServerUrl = serverUrl, Realm = "gaeco" };

        Assert.Equal("https://keycloak.example.com/realms/gaeco", options.RealmUrl);
    }

    [Fact]
    public void Audience_IsTheServicesClient_UnlessSetOtherwise()
    {
        var options = new KeycloakOptions { ClientId = "app-excel-importer" };

        Assert.Equal("app-excel-importer", options.Audience);
        options.Audience = "other";
        Assert.Equal("other", options.Audience);
    }

    // A token issued for another client of the realm must not reach the API.
    [Fact]
    public void BearerTokens_MustNameTheServicesClientInAud()
    {
        var services = new ServiceCollection();
        services.AddOptions<KeycloakOptions>().Configure(o =>
        {
            o.ServerUrl = "https://keycloak.example.com";
            o.Realm = "gaeco";
            o.ClientId = "app-excel-importer";
        });
        services.AddKeycloakAuthentication(new HostingEnvironment { EnvironmentName = Environments.Production });

        var jwt = services.BuildServiceProvider()
            .GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        Assert.True(jwt.TokenValidationParameters.ValidateAudience);
        Assert.Equal("app-excel-importer", jwt.TokenValidationParameters.ValidAudience);
    }
}
