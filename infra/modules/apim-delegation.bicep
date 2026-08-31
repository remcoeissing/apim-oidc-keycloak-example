param apimName string
param delegationEndpointUrl string
param enablePortalDelegation bool
param functionIdentityPrincipalId string
@secure()
param validationKey string
@secure()
param validationSecondaryKey string

resource apim 'Microsoft.ApiManagement/service@2024-05-01' existing = {
  name: apimName
}

resource delegation 'Microsoft.ApiManagement/service/portalsettings@2024-05-01' = if (enablePortalDelegation) {
  parent: apim
  name: 'delegation'
  properties: any({
    subscriptions: {
      enabled: false
    }
    url: delegationEndpointUrl
    userRegistration: {
      enabled: true
    }
    validationKey: validationKey
    validationSecondaryKey: validationSecondaryKey
  })
}

resource signup 'Microsoft.ApiManagement/service/portalsettings@2024-05-01' = if (enablePortalDelegation) {
  parent: apim
  name: 'signup'
  properties: {
    enabled: false
    termsOfService: {
      consentRequired: false
      enabled: false
      text: ''
    }
  }
}

resource apimContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(apim.id, functionIdentityPrincipalId, 'API Management Service Contributor')
  scope: apim
  properties: {
    principalId: functionIdentityPrincipalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '312a565d-c81f-4fd8-895a-4e21e48d571c')
  }
}