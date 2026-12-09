# COG Platform — Terraform Infrastructure

Deploys all COG microservices infrastructure to AWS using Terraform 1.6+.

## Architecture

```
┌─────────────────────────────────────────────────────────┐
│                      AWS Account                        │
│                                                         │
│  ┌──────────────────────────────────────────────────┐  │
│  │              VPC  (10.x.0.0/16)                  │  │
│  │                                                  │  │
│  │  Public Subnets (×3 AZs)    Private Subnets      │  │
│  │  ┌─────────┐               ┌──────────────────┐  │  │
│  │  │   ALB   │               │   EKS Node Group  │  │  │
│  │  │  :80→   │               │  t3.large × 2-8   │  │  │
│  │  │  :443   │               │                  │  │  │
│  │  └────┬────┘               │  auth-svc  :5001  │  │  │
│  │       │                    │  accts-svc :5002  │  │  │
│  │  NAT  │                    │  admin-svc :5003  │  │  │
│  │  GW   │                    │  alerts-svc:5004  │  │  │
│  │       │                    │  betting-svc:5005 │  │  │
│  │       │                    │  lottery-svc:5006 │  │  │
│  │       │                    │  reports-svc:5007 │  │  │
│  │       │                    └──────────────────┘  │  │
│  │       │                    ┌──────────────────┐  │  │
│  │       │                    │  RDS SQL Server   │  │  │
│  │       │                    │  :1433            │  │  │
│  │       │                    └──────────────────┘  │  │
│  │       │                    ┌──────────────────┐  │  │
│  │       │                    │  ElastiCache Redis│  │  │
│  │       │                    │  :6379            │  │  │
│  │       │                    └──────────────────┘  │  │
│  └──────────────────────────────────────────────────┘  │
│                                                         │
│  S3 + CloudFront (one distribution per SPA):           │
│  betting-ui · admin-ui · accounts-ui · lottery-ui · reports-ui · casino-ui │
└─────────────────────────────────────────────────────────┘
```

## How a browser reaches the services

Each SPA is served by its own CloudFront distribution, and its API calls go to the same
origin, exactly as in the demo (`demo/nginx/<app>-ui.conf`):

| Path (in match order) | Service |
|---|---|
| `/api/auth*` | auth-service |
| `/accounts-api/*` (betting-ui only; rewritten to `/api/*`) | accounts-service |
| `/betting-api/*` (accounts-ui only; rewritten to `/api/*`) | betting-service (agent reports) |
| `/hubs/*` (betting-ui only) | alerts-service |
| `/api/*` | the SPA's own service (betting, admin, accounts, lottery, reports, casino) |
| anything else | the S3 bucket; a path without a file extension gets `index.html` |

```
browser ─► CloudFront ─┬─ /api/*, /*-api/*, /hubs/* ──────► HTTPS ─► ALB ─► EKS node :300x0 ─► service pod
                       └─ everything else ───────────────────────────► S3 (index.html for app routes)
```

- Every API path is an origin on the ALB that adds two headers: `X-Cog-Service` (which
  service) and `X-Origin-Verify` (a per-environment secret, `random_password.origin_verify`).
  The ALB's HTTPS listener forwards a request only when both match, and answers 403 otherwise.
- The ALB accepts only CloudFront's origin-facing addresses (managed prefix list), on 443.
- Each service's Kubernetes Service is a `NodePort` with a fixed port (auth 30010, accounts
  30020, alerts 30030, admin 30040, betting 30050, lottery 30060, reports 30070, casino 30080).
  The ALB target groups are the node group's instances on those ports, health-checked on
  `/health/ready`. The ports are the `services` map in `modules/alb`; change both together.
- API responses are never cached, and every header but `Host` (so `Authorization` too) is
  passed on.
- SPA routing is a CloudFront Function on the S3 behaviour, not a distribution-wide error
  page, so a service's own 404 or 403 reaches the app unchanged.

## Module Reference

| Module | Description |
|---|---|
| `networking` | VPC, 3 public + 3 private subnets, IGW, NAT, route tables |
| `eks` | EKS cluster + managed node group + IAM roles + OIDC provider |
| `rds` | RDS SQL Server SE 15.x, encrypted storage, subnet group, security group |
| `redis` | ElastiCache Redis replication group, TLS, subnet group |
| `alb` | Application Load Balancer (HTTPS only, from CloudFront only), a target group and header rule per service |
| `s3-frontend` | S3 bucket (private), CloudFront OAC distribution, SPA routing function, API routes to the ALB |

## Environments

| Environment | VPC CIDR | EKS nodes | RDS class | Notes |
|---|---|---|---|---|
| `dev` | 10.0.0.0/16 | 2–5 × t3.large | db.t3.large | Single-AZ RDS, 1 Redis node |
| `staging` | 10.2.0.0/16 | 2–8 × t3.large | db.t3.xlarge | Single-AZ RDS, 1 Redis node |
| `prod` | 10.1.0.0/16 | 3–20 × t3.xlarge | db.r6g.xlarge | Multi-AZ RDS, 2 Redis nodes |

## Deploying

### Prerequisites

```bash
# Install Terraform 1.6+
terraform --version

# Configure AWS credentials
aws configure   # or use IAM role / OIDC

# Create remote state bucket (one-time)
aws s3 mb s3://cog-terraform-state --region us-east-1
aws s3api put-bucket-versioning \
  --bucket cog-terraform-state \
  --versioning-configuration Status=Enabled
aws dynamodb create-table \
  --table-name cog-terraform-locks \
  --attribute-definitions AttributeName=LockID,AttributeType=S \
  --key-schema AttributeName=LockID,KeyType=HASH \
  --billing-mode PAY_PER_REQUEST \
  --region us-east-1
```

### Before the first apply: certificate and API host name

CloudFront reaches the ALB over HTTPS and checks its certificate, so each environment needs:

- `api_origin_domain`: a DNS name for the ALB, such as `api.dev.example.com`;
- `alb_certificate_arn`: an ACM certificate for that name, in the environment's region.

After the apply, point `api_origin_domain` at the `alb_dns_name` output (a Route 53 alias or
a CNAME). Until it resolves, the SPAs load but their API calls fail at CloudFront (502).

CI (`terraform.yml`) reads them from the secrets `ALB_CERTIFICATE_ARN_<ENV>` and
`API_ORIGIN_DOMAIN_<ENV>` (for example `ALB_CERTIFICATE_ARN_DEV`).

### Apply an environment

```bash
cd terraform/environments/dev

terraform init
terraform plan  -var="db_password=$DB_PASSWORD" -var="alb_certificate_arn=$CERT_ARN" -var="api_origin_domain=$API_HOST"
terraform apply -var="db_password=$DB_PASSWORD" -var="alb_certificate_arn=$CERT_ARN" -var="api_origin_domain=$API_HOST"
```

### Tear down (dev only — prod has deletion protection)

```bash
terraform destroy -var="db_password=$DB_PASSWORD"
```

## Secrets Management

- **Database password**: passed as `var.db_password` — set via CI secret `TF_VAR_db_password`
- **JWT secret**: stored in AWS Secrets Manager `cog-{env}-jwt-secret` — injected into pods via K8s secret
- **SMTP credentials**: stored in `SystemConfigurations` table (encrypted flag)

## Adding a New Service to EKS

1. Build Docker image and push to ECR
2. Add `k8s/deployment.yaml` in the service directory, with a `NodePort` Service on a free
   fixed port (the next is 30090)
3. Add the service and that port to the `services` map in `modules/alb`
4. Route its paths from the SPAs that call it (`api_service` / `extra_api_routes` of `s3-frontend`)
5. Update `k8s/deployment.yaml` with correct image tag via `envsubst`
6. `kubectl apply -f k8s/deployment.yaml`

There is no ingress controller: the ALB, its target groups and its rules are all Terraform.
