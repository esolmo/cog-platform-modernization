# Creates the application namespace and the JWT signing key every service reads from the
# "cog-jwt-secret" Kubernetes secret (key "secret-key"). The key is generated here, kept in
# AWS Secrets Manager as the source of truth, and mirrored into the cluster, so no signing key
# ever lives in source control or appsettings.json (review finding #5).
terraform {
  required_providers {
    aws        = { source = "hashicorp/aws", version = "~> 5.0" }
    kubernetes = { source = "hashicorp/kubernetes", version = "~> 2.30" }
    random     = { source = "hashicorp/random", version = "~> 3.6" }
  }
}

variable "project"     { type = string }
variable "environment" { type = string }
variable "namespace" {
  type    = string
  default = "cog"
}

locals {
  name = "${var.project}-${var.environment}"
}

resource "kubernetes_namespace_v1" "app" {
  metadata {
    name = var.namespace
    labels = {
      "app.kubernetes.io/part-of" = var.project
      # Enforce the "restricted" Pod Security Standard: the deployments run as non-root,
      # drop all capabilities and use a read-only root filesystem.
      "pod-security.kubernetes.io/enforce" = "restricted"
    }
  }
}

# 64 random bytes, base64-encoded: well above the 256-bit minimum the services enforce.
resource "random_bytes" "jwt_signing_key" {
  length = 64
}

resource "aws_secretsmanager_secret" "jwt_signing_key" {
  name                    = "${local.name}-jwt-secret"
  description             = "JWT signing key shared by the ${var.project} services (${var.environment})"
  recovery_window_in_days = var.environment == "prod" ? 30 : 0
}

resource "aws_secretsmanager_secret_version" "jwt_signing_key" {
  secret_id     = aws_secretsmanager_secret.jwt_signing_key.id
  secret_string = random_bytes.jwt_signing_key.base64
}

resource "kubernetes_secret_v1" "jwt" {
  metadata {
    name      = "cog-jwt-secret"
    namespace = kubernetes_namespace_v1.app.metadata[0].name
  }
  data = {
    "secret-key" = random_bytes.jwt_signing_key.base64
  }
  type = "Opaque"
}

# 256-bit AES key for admin-service's configuration values marked IsEncrypted. Like the JWT key it
# lives in Secrets Manager and is mirrored into the cluster ("cog-admin-config-key", key
# "encryption-key"), never in the database it protects. To rotate: put the old key in
# ConfigEncryption__PreviousKeys__0, replace this one, and restart; admin-service re-encrypts the
# stored values at start-up, after which the old key can be removed.
resource "random_bytes" "admin_config_key" {
  length = 32
}

resource "aws_secretsmanager_secret" "admin_config_key" {
  name                    = "${local.name}-admin-config-key"
  description             = "Key encrypting admin-service configuration values (${var.environment})"
  recovery_window_in_days = var.environment == "prod" ? 30 : 0
}

resource "aws_secretsmanager_secret_version" "admin_config_key" {
  secret_id     = aws_secretsmanager_secret.admin_config_key.id
  secret_string = random_bytes.admin_config_key.base64
}

resource "kubernetes_secret_v1" "admin_config_key" {
  metadata {
    name      = "cog-admin-config-key"
    namespace = kubernetes_namespace_v1.app.metadata[0].name
  }
  data = {
    "encryption-key" = random_bytes.admin_config_key.base64
  }
  type = "Opaque"
}

output "namespace"             { value = kubernetes_namespace_v1.app.metadata[0].name }
output "jwt_secret_arn"        { value = aws_secretsmanager_secret.jwt_signing_key.arn }
output "admin_config_key_arn"  { value = aws_secretsmanager_secret.admin_config_key.arn }
