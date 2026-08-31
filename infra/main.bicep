targetScope = 'resourceGroup'

@description('The azd environment name.')
param environmentName string

@description('The Azure region for the experiment.')
param location string

@description('Existing API Management service name.')
@minLength(1)
param apimName string

@description('Resource group containing the existing API Management service.')
@minLength(1)
param apimResourceGroupName string

@description('Subscription containing the existing API Management service.')
param apimSubscriptionId string = subscription().subscriptionId

@description('Existing APIM product identifier to protect.')
@minLength(1)
param apimProductName string

@description('Name shown for the APIM OAuth authorization server.')
@minLength(1)
param authorizationServerName string = 'keycloak'

@description('Keycloak realm name.')
@minLength(1)
param keycloakRealmName string = 'apim'

@description('Audience expected by the protected APIs.')
@minLength(1)
param apiAudience string = 'apim-api'

@description('Apply the APIM product JWT policy after the Keycloak realm has been bootstrapped.')
param applyProductPolicy bool = false

@secure()
@description('Initial Keycloak administrator password.')
param keycloakAdminPassword string

@secure()
@description('PostgreSQL administrator password.')
param postgresAdminPassword string

@secure()
@description('OAuth client secret shared by Keycloak and APIM.')
param developerPortalClientSecret string

@secure()
@description('OIDC client secret used by the developer portal delegation Function.')
param delegationClientSecret string

@secure()
@description('Base64-encoded APIM delegation validation key.')
param delegationValidationKey string

@secure()
@description('Base64-encoded secondary APIM delegation validation key used for key rotation.')
param delegationValidationSecondaryKey string

@description('Enable APIM portal delegation only after the Function code and Keycloak client are deployed.')
param enablePortalDelegation bool = false

@description('Principal that azd uses to upload the Function deployment package.')
param deployerPrincipalId string = deployer().objectId

var resourceToken = uniqueString(subscription().id, resourceGroup().id, location, environmentName)

module keycloak './modules/keycloak.bicep' = {
  name: 'azmod${resourceToken}'
  params: {
    developerPortalClientSecret: developerPortalClientSecret
    keycloakAdminPassword: keycloakAdminPassword
    keycloakRealmName: keycloakRealmName
    location: location
    postgresAdminPassword: postgresAdminPassword
    resourceToken: resourceToken
  }
}

module apimOidc './modules/apim-oidc.bicep' = {
  name: 'azapim${resourceToken}'
  scope: resourceGroup(apimSubscriptionId, apimResourceGroupName)
  params: {
    apiAudience: apiAudience
    applyProductPolicy: applyProductPolicy
    apimName: apimName
    apimProductName: apimProductName
    authorizationServerName: authorizationServerName
    developerPortalClientSecret: developerPortalClientSecret
    keycloakDiscoveryUrl: keycloak.outputs.discoveryUrl
    keycloakIssuerUrl: keycloak.outputs.realmUrl
    keycloakTokenUrl: keycloak.outputs.tokenUrl
    keycloakAuthorizationUrl: keycloak.outputs.authorizationUrl
    keycloakRealmUrl: keycloak.outputs.realmUrl
  }
}

var apimResourceId = '/subscriptions/${apimSubscriptionId}/resourceGroups/${apimResourceGroupName}/providers/Microsoft.ApiManagement/service/${apimName}'

module delegationFunction './modules/delegation-function.bicep' = {
  name: 'azfn${resourceToken}'
  params: {
    apimDeveloperPortalUrl: apimOidc.outputs.developerPortalUrl
    apimResourceId: apimResourceId
    deployerPrincipalId: deployerPrincipalId
    delegationClientSecret: delegationClientSecret
    delegationValidationKey: delegationValidationKey
    keycloakIssuer: keycloak.outputs.realmUrl
    keyVaultName: keycloak.outputs.keyVaultName
    location: location
    logAnalyticsWorkspaceId: keycloak.outputs.logAnalyticsWorkspaceId
    resourceToken: resourceToken
  }
}

module apimDelegation './modules/apim-delegation.bicep' = {
  name: 'azapimd${resourceToken}'
  scope: resourceGroup(apimSubscriptionId, apimResourceGroupName)
  params: {
    apimName: apimName
    delegationEndpointUrl: delegationFunction.outputs.endpointUrl
    enablePortalDelegation: enablePortalDelegation
    functionIdentityPrincipalId: delegationFunction.outputs.identityPrincipalId
    validationKey: delegationValidationKey
    validationSecondaryKey: delegationValidationSecondaryKey
  }
}

output RESOURCE_GROUP_ID string = resourceGroup().id
output AZURE_CONTAINER_REGISTRY_ENDPOINT string = keycloak.outputs.containerRegistryEndpoint
output KEYCLOAK_URL string = keycloak.outputs.keycloakUrl
output KEYCLOAK_REALM_URL string = keycloak.outputs.realmUrl
output KEYCLOAK_DISCOVERY_URL string = keycloak.outputs.discoveryUrl
output APIM_OAUTH_REDIRECT_URI string = apimOidc.outputs.oauthRedirectUri
output DELEGATION_CALLBACK_URI string = delegationFunction.outputs.callbackUrl
output DELEGATION_ENDPOINT_URL string = delegationFunction.outputs.endpointUrl
output SERVICE_DELEGATION_NAME string = delegationFunction.outputs.functionName
