# APIM Keycloak OIDC Experiment

This repository deploys a persistent Keycloak OpenID Connect provider on Azure Container Apps, delegates Azure API Management Developer Portal sign-in to Keycloak through an Azure Function, and adds an OAuth authorization server plus a JWT policy to an existing APIM product.

This project was written with the support of AI using GitHub Copilot.

## Architecture

The deployment creates a Container Apps environment, Keycloak, PostgreSQL Flexible Server, Key Vault, Log Analytics, a Flex Consumption Azure Function, Application Insights, managed identities, and the storage and container registry required by those workloads. The existing APIM service is referenced rather than recreated. The Keycloak Container App has public HTTPS ingress, one maximum replica, and zero minimum replicas. PostgreSQL is the persistent store for realm configuration, users, OAuth clients, and signing keys.

Keycloak serves two separate OIDC clients. The delegation client signs users into the managed Developer Portal and the Function creates or finds their APIM user account. The existing OAuth authorization server remains dedicated to bearer tokens used by the portal **Try it** console. Product subscriptions are not delegated: users request and manage them through the standard Developer Portal workflow.

## Prerequisites

- Azure CLI, Azure Developer CLI, and Bicep.
- Contributor permissions on a new resource group and API Management Service Contributor permissions on the existing APIM service.
- An existing APIM product with at least one API.
- A new resource group in an available region. The current `azd` environment uses `swedencentral`, which supports Container Apps and PostgreSQL Flexible Server for this experiment.

## Configure azd

```powershell
azd auth login
azd init
azd env new dev
azd env set AZURE_SUBSCRIPTION_ID <subscription-id>
azd env set AZURE_RESOURCE_GROUP <new-resource-group>
azd env set AZURE_LOCATION swedencentral
azd env set APIM_NAME <existing-apim-name>
azd env set APIM_RESOURCE_GROUP_NAME <existing-apim-resource-group>
azd env set APIM_PRODUCT_NAME <existing-product-id>
azd env set AUTHORIZATION_SERVER_NAME keycloak
azd env set KEYCLOAK_REALM_NAME apim
azd env set API_AUDIENCE apim-api
azd env set APPLY_PRODUCT_POLICY false
azd env set KEYCLOAK_ADMIN_PASSWORD <strong-password>
azd env set POSTGRES_ADMIN_PASSWORD <strong-password>
azd env set DEVELOPER_PORTAL_CLIENT_SECRET <long-random-secret>
azd env set DELEGATION_CLIENT_SECRET <different-long-random-secret>
azd env set DELEGATION_VALIDATION_KEY <base64-encoded-64-byte-key>
azd env set DELEGATION_VALIDATION_SECONDARY_KEY <different-base64-encoded-64-byte-key>
azd env set ENABLE_PORTAL_DELEGATION false
```

Generate the delegation values locally when needed:

```powershell
$delegationClientSecret = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))
$delegationValidationKey = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(64))
$delegationValidationSecondaryKey = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(64))
azd env set DELEGATION_CLIENT_SECRET $delegationClientSecret
azd env set DELEGATION_VALIDATION_KEY $delegationValidationKey
azd env set DELEGATION_VALIDATION_SECONDARY_KEY $delegationValidationSecondaryKey
```

Do not commit `.azure/<environment>/.env`. The Bicep template writes runtime secrets to Key Vault. The Function resolves its secrets through versioned Key Vault references using its user-assigned managed identity.

Validate before provisioning:

```powershell
az bicep build --file infra/main.bicep
azd provision --preview
```

After reviewing the preview, provision the infrastructure and deploy the Function:

```powershell
azd provision
azd deploy delegation
```

The first provision leaves the APIM product policy and portal delegation disabled. APIM validates the OIDC discovery URL when the policy is created, and delegation must not redirect users until the Function code and Keycloak client are ready.

## Bootstrap Keycloak

Obtain the deployment outputs:

```powershell
$outputs = az deployment group show --resource-group <new-resource-group> --name <deployment-name> --query properties.outputs -o json | ConvertFrom-Json
```

Run the script after Keycloak is healthy. It creates a missing realm and idempotently creates or updates the dedicated delegation client in an existing realm.

```powershell
.\scripts\configure-keycloak.ps1 `
  -KeycloakUrl <KEYCLOAK_URL output> `
  -RealmName apim `
  -ApiAudience apim-api `
  -ApimOAuthRedirectUri <APIM_OAUTH_REDIRECT_URI output> `
  -DeveloperPortalClientSecret <same secret provided to azd> `
  -DelegationCallbackUri <DELEGATION_CALLBACK_URI output> `
  -DelegationClientSecret (ConvertTo-SecureString $delegationClientSecret -AsPlainText -Force) `
  -TestUserName apim-tester `
  -TestUserEmail apim-tester@example.invalid `
  -TestUserPassword (Read-Host -AsSecureString) `
  -KeycloakAdminPassword (Read-Host -AsSecureString)
```

The OIDC discovery URL is `<KEYCLOAK_URL>/realms/apim/.well-known/openid-configuration`.

Verify that the discovery URL returns HTTP 200 and that `<DELEGATION_ENDPOINT_URL output>?operation=SignUp` returns HTTP 403. Then enable the product policy and portal delegation and provision again:

```powershell
azd env set APPLY_PRODUCT_POLICY true
azd env set ENABLE_PORTAL_DELEGATION true
azd provision --preview
azd provision
```

## Complete APIM Portal Setup

1. In APIM, open **Developer portal > OAuth 2.0 + OpenID Connect** and verify the generated Keycloak authorization server values.
2. Assign the Keycloak authorization server to every API in the selected product under the API **Settings > Security** section.
3. Publish the Developer Portal after enabling delegation. Portal configuration changes do not become active until publication completes.
4. Select the delegated sign-in option, authenticate with the Keycloak test user, and verify that an active APIM user is created and returned to the portal.
5. Request a **product-scoped** subscription through the standard portal workflow, then use **Try it** and authorize through the separate Keycloak OAuth client.
6. Verify that the existing Entra ID sign-in option still works. The deployment does not remove or modify APIM identity providers, but coexistence should be confirmed before production use.

Native signup is disabled, and delegated `SignUp` requests are denied by the Function. The generated product policy requires a bearer token with audience `apim-api`. It also removes the subscription key before forwarding to the backend. Product-scoped keys are required because API-scoped and all-API keys do not apply product-level policies.

## Cost Controls and Teardown

- The Container App scales to zero, so no Container Apps resource-consumption charge applies while it is stopped. The first login after idle can incur a cold start.
- PostgreSQL is the recurring cost floor. This experiment uses a single burstable `Standard_B1ms` server, 32 GiB storage, seven-day backups, and no HA.
- Avoid private networking, managed certificates/custom domains, dedicated Container Apps profiles, PostgreSQL HA, high-volume diagnostics, and always-on replicas unless the experiment needs them.
- Check costs by the dedicated resource group. When done, delete only that dedicated resource group:

```powershell
az group delete --name <new-resource-group> --yes --no-wait
```

Deleting a resource group is destructive. Confirm it contains no shared resources first.

## License

This project is licensed under the [MIT License](LICENSE).