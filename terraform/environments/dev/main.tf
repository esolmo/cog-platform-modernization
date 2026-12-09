terraform {
  required_version = ">= 1.6"
  required_providers {
    aws        = { source = "hashicorp/aws", version = "~> 5.0" }
    kubernetes = { source = "hashicorp/kubernetes", version = "~> 2.30" }
    random     = { source = "hashicorp/random", version = "~> 3.6" }
  }

  backend "s3" {
    bucket         = "cog-terraform-state"
    key            = "dev/terraform.tfstate"
    region         = "us-east-1"
    encrypt        = true
    dynamodb_table = "cog-terraform-locks"
  }
}

provider "aws" {
  region = var.aws_region
  default_tags {
    tags = {
      Project     = "cog"
      Environment = "dev"
      ManagedBy   = "terraform"
    }
  }
}

module "networking" {
  source      = "../../modules/networking"
  project     = "cog"
  environment = "dev"
  vpc_cidr    = "10.0.0.0/16"
}

module "eks" {
  source              = "../../modules/eks"
  project             = "cog"
  environment         = "dev"
  vpc_id              = module.networking.vpc_id
  private_subnet_ids  = module.networking.private_subnet_ids
  node_min_size       = 2
  node_max_size       = 5
  node_desired_size   = 2
  node_instance_types = ["t3.large"]
  public_access_cidrs = var.eks_public_access_cidrs
}

data "aws_eks_cluster_auth" "main" {
  name = module.eks.cluster_name
}

provider "kubernetes" {
  host                   = module.eks.cluster_endpoint
  cluster_ca_certificate = base64decode(module.eks.cluster_certificate_authority)
  token                  = data.aws_eks_cluster_auth.main.token
}

module "k8s_secrets" {
  source      = "../../modules/k8s-secrets"
  project     = "cog"
  environment = "dev"
}

module "rds" {
  source              = "../../modules/rds"
  project             = "cog"
  environment         = "dev"
  vpc_id              = module.networking.vpc_id
  private_subnet_ids  = module.networking.private_subnet_ids
  db_password         = var.db_password
  instance_class      = "db.t3.large"
  allowed_cidr_blocks = ["10.0.0.0/8"]
}

module "redis" {
  source              = "../../modules/redis"
  project             = "cog"
  environment         = "dev"
  vpc_id              = module.networking.vpc_id
  private_subnet_ids  = module.networking.private_subnet_ids
  allowed_cidr_blocks = ["10.0.0.0/8"]
}

module "alb" {
  source            = "../../modules/alb"
  project           = "cog"
  environment       = "dev"
  vpc_id            = module.networking.vpc_id
  public_subnet_ids = module.networking.public_subnet_ids

  certificate_arn             = var.alb_certificate_arn
  origin_verify_secret        = random_password.origin_verify.result
  node_autoscaling_group_name = module.eks.node_autoscaling_group_name
  node_security_group_id      = module.eks.node_security_group_id
}

# CloudFront proves itself to the ALB with this (X-Origin-Verify); see modules/alb.
resource "random_password" "origin_verify" {
  length  = 48
  special = false
}

module "betting_ui" {
  source      = "../../modules/s3-frontend"
  project     = "cog"
  environment = "dev"
  app_name    = "betting"

  api_origin_domain    = var.api_origin_domain
  origin_verify_secret = random_password.origin_verify.result
  api_service          = "betting"
  extra_api_routes = [
    # Players' balance and figures come from accounts-service itself (see betting-ui README).
    { path_pattern = "/accounts-api/*", service = "accounts", rewrite_from = "/accounts-api/", rewrite_to = "/api/" },
    { path_pattern = "/hubs/*", service = "alerts" },
  ]
}

module "admin_ui" {
  source      = "../../modules/s3-frontend"
  project     = "cog"
  environment = "dev"
  app_name    = "admin"

  api_origin_domain    = var.api_origin_domain
  origin_verify_secret = random_password.origin_verify.result
  api_service          = "admin"
}

module "accounts_ui" {
  source      = "../../modules/s3-frontend"
  project     = "cog"
  environment = "dev"
  app_name    = "accounts"

  api_origin_domain    = var.api_origin_domain
  origin_verify_secret = random_password.origin_verify.result
  api_service          = "accounts"
  extra_api_routes = [
    # Agent reports from wagers (weekly figures) come from betting-service (see accounts-ui README).
    { path_pattern = "/betting-api/*", service = "betting", rewrite_from = "/betting-api/", rewrite_to = "/api/" },
  ]
}

module "lottery_ui" {
  source      = "../../modules/s3-frontend"
  project     = "cog"
  environment = "dev"
  app_name    = "lottery"

  api_origin_domain    = var.api_origin_domain
  origin_verify_secret = random_password.origin_verify.result
  api_service          = "lottery"
}

module "reports_ui" {
  source      = "../../modules/s3-frontend"
  project     = "cog"
  environment = "dev"
  app_name    = "reports"

  api_origin_domain    = var.api_origin_domain
  origin_verify_secret = random_password.origin_verify.result
  api_service          = "reports"
}

module "casino_ui" {
  source      = "../../modules/s3-frontend"
  project     = "cog"
  environment = "dev"
  app_name    = "casino"

  api_origin_domain    = var.api_origin_domain
  origin_verify_secret = random_password.origin_verify.result
  api_service          = "casino"
}

variable "aws_region" {
  type    = string
  default = "us-east-1"
}
variable "db_password" {
  type      = string
  sensitive = true
}

# CIDRs that may reach the EKS API (VPN / office / CI egress). Empty = private endpoint only.
variable "eks_public_access_cidrs" {
  type    = list(string)
  default = []
}

output "cluster_endpoint" { value = module.eks.cluster_endpoint }
output "rds_endpoint" { value = module.rds.endpoint }
output "redis_endpoint" { value = module.redis.primary_endpoint }
output "alb_dns_name" { value = module.alb.alb_dns_name }
output "betting_ui_domain" { value = module.betting_ui.cloudfront_domain }
output "admin_ui_domain" { value = module.admin_ui.cloudfront_domain }
output "accounts_ui_domain" { value = module.accounts_ui.cloudfront_domain }
output "lottery_ui_domain" { value = module.lottery_ui.cloudfront_domain }
output "reports_ui_domain" { value = module.reports_ui.cloudfront_domain }
output "casino_ui_domain" { value = module.casino_ui.cloudfront_domain }

# ACM certificate (this region) for api_origin_domain, used by the ALB's HTTPS listener.
variable "alb_certificate_arn" {
  type = string
}

# DNS name CloudFront uses to reach the ALB (point it at alb_dns_name, e.g. a Route 53
# alias). It must be covered by alb_certificate_arn.
variable "api_origin_domain" {
  type = string
}
