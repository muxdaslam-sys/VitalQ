@description('Existing Key Vault name to grant access policy on.')
param keyVaultName string

@description('Principal ID of the ca-vitalq-api Managed Identity for secret access.')
param apiPrincipalId string

resource existingKeyVault 'Microsoft.KeyVault/vaults@2023-07-01' existing = {
  name: keyVaultName
}

// Uses name: 'add' so re-deployments never wipe existing human/admin or service access policies.
resource apiAccessPolicy 'Microsoft.KeyVault/vaults/accessPolicies@2023-07-01' = if (!empty(apiPrincipalId)) {
  parent: existingKeyVault
  name: 'add'
  properties: {
    accessPolicies: [
      {
        tenantId: subscription().tenantId
        objectId: apiPrincipalId
        permissions: {
          secrets: [
            'get'
            'list'
          ]
        }
      }
    ]
  }
}
