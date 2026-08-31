param apiAudience string
param applyProductPolicy bool
param apimName string
param apimProductName string
param authorizationServerName string
@secure()
param developerPortalClientSecret string
param keycloakAuthorizationUrl string
param keycloakDiscoveryUrl string
param keycloakIssuerUrl string
param keycloakRealmUrl string
param keycloakTokenUrl string

resource apim 'Microsoft.ApiManagement/service@2023-05-01-preview' existing = {
  name: apimName
}

resource authorizationServer 'Microsoft.ApiManagement/service/authorizationServers@2023-05-01-preview' = {
  parent: apim
  name: authorizationServerName
  properties: {
    displayName: 'Keycloak'
    description: 'Keycloak authorization server for Developer Portal test-console authorization.'
    clientRegistrationEndpoint: '${keycloakRealmUrl}/clients-registrations/openid-connect'
    authorizationEndpoint: keycloakAuthorizationUrl
    authorizationMethods: [
      'GET'
    ]
    tokenEndpoint: keycloakTokenUrl
    clientAuthenticationMethod: [
      'Basic'
    ]
    bearerTokenSendingMethods: [
      'authorizationHeader'
    ]
    grantTypes: [
      'authorizationCode'
    ]
    defaultScope: 'openid profile ${apiAudience}'
    clientId: 'developer-portal-test-console'
    clientSecret: developerPortalClientSecret
  }
}

resource product 'Microsoft.ApiManagement/service/products@2023-05-01-preview' existing = {
  parent: apim
  name: apimProductName
}

var productPolicyXml = '<policies><inbound><base /><validate-jwt header-name="Authorization" require-scheme="Bearer" require-expiration-time="true" require-signed-tokens="true" failed-validation-httpcode="401" failed-validation-error-message="Unauthorized. Access token is missing or invalid."><openid-config url="${keycloakDiscoveryUrl}" /><audiences><audience>${apiAudience}</audience></audiences><issuers><issuer>${keycloakIssuerUrl}</issuer></issuers></validate-jwt><set-header name="Ocp-Apim-Subscription-Key" exists-action="delete" /></inbound><backend><base /></backend><outbound><base /></outbound><on-error><base /></on-error></policies>'

resource productPolicy 'Microsoft.ApiManagement/service/products/policies@2023-05-01-preview' = if (applyProductPolicy) {
  parent: product
  name: 'policy'
  properties: {
    format: 'rawxml'
    value: productPolicyXml
  }
  dependsOn: [
    authorizationServer
  ]
}

output oauthRedirectUri string = '${apim.properties.developerPortalUrl}/signin-oauth/code/callback/${authorizationServerName}'
output developerPortalUrl string = apim.properties.developerPortalUrl
