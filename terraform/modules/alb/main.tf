terraform {
  required_providers {
    aws = { source = "hashicorp/aws", version = "~> 5.0" }
  }
}

variable "project" { type = string }
variable "environment" { type = string }
variable "vpc_id" { type = string }
variable "public_subnet_ids" { type = list(string) }

# ACM certificate (in this region) for the DNS name CloudFront uses to reach the ALB
# (the frontends' api_origin_domain). CloudFront checks it, so the ALB's own *.elb name
# cannot be used.
variable "certificate_arn" { type = string }

# Shared secret CloudFront sends in X-Origin-Verify. Requests without it are refused, so
# only this account's distributions reach the services. Letters and digits only: ALB
# header conditions treat * and ? as wildcards.
variable "origin_verify_secret" {
  type      = string
  sensitive = true
  validation {
    condition     = can(regex("^[A-Za-z0-9]{32,}$", var.origin_verify_secret))
    error_message = "origin_verify_secret must be at least 32 letters or digits."
  }
}

# EKS nodes the services run on: the node group's Auto Scaling group and security group.
variable "node_autoscaling_group_name" { type = string }
variable "node_security_group_id" { type = string }

# Services reachable through the ALB, by the name CloudFront sends in X-Cog-Service.
# node_port must match the nodePort of the service's Kubernetes Service
# (<service>-service/k8s/deployment.yaml). sticky keeps a client on one pod (SignalR).
variable "services" {
  type = map(object({
    node_port = number
    sticky    = optional(bool, false)
  }))
  default = {
    auth     = { node_port = 30010 }
    accounts = { node_port = 30020 }
    alerts   = { node_port = 30030, sticky = true }
    admin    = { node_port = 30040 }
    betting  = { node_port = 30050 }
    lottery  = { node_port = 30060 }
    reports  = { node_port = 30070 }
    casino   = { node_port = 30080 }
  }
}

locals {
  name          = "${var.project}-${var.environment}"
  service_names = sort(keys(var.services))
}

# Only CloudFront reaches the ALB: its origin-facing address ranges, HTTPS only.
data "aws_ec2_managed_prefix_list" "cloudfront" {
  name = "com.amazonaws.global.cloudfront.origin-facing"
}

resource "aws_security_group" "alb" {
  name        = "${local.name}-alb-sg"
  description = "ALB security group"
  vpc_id      = var.vpc_id

  ingress {
    description     = "HTTPS from CloudFront"
    from_port       = 443
    to_port         = 443
    protocol        = "tcp"
    prefix_list_ids = [data.aws_ec2_managed_prefix_list.cloudfront.id]
  }

  egress {
    from_port   = 0
    to_port     = 0
    protocol    = "-1"
    cidr_blocks = ["0.0.0.0/0"]
  }

  tags = { Name = "${local.name}-alb-sg" }
}

resource "aws_lb" "main" {
  name               = "${local.name}-alb"
  internal           = false
  load_balancer_type = "application"
  security_groups    = [aws_security_group.alb.id]
  subnets            = var.public_subnet_ids

  drop_invalid_header_fields = true
  enable_deletion_protection = var.environment == "prod"
  tags                       = { Name = "${local.name}-alb" }
}

# One target group per service: the EKS nodes, on the service's node port.
resource "aws_lb_target_group" "service" {
  for_each = var.services

  name                 = "${local.name}-${each.key}"
  port                 = each.value.node_port
  protocol             = "HTTP"
  target_type          = "instance"
  vpc_id               = var.vpc_id
  deregistration_delay = 30

  health_check {
    path                = "/health/ready"
    matcher             = "200"
    interval            = 15
    healthy_threshold   = 2
    unhealthy_threshold = 3
  }

  stickiness {
    type    = "lb_cookie"
    enabled = each.value.sticky
  }

  tags = { Name = "${local.name}-${each.key}", Service = each.key }
}

resource "aws_autoscaling_attachment" "service" {
  for_each = var.services

  autoscaling_group_name = var.node_autoscaling_group_name
  lb_target_group_arn    = aws_lb_target_group.service[each.key].arn
}

# The ALB may reach each service's node port on the nodes.
resource "aws_vpc_security_group_ingress_rule" "nodes_from_alb" {
  for_each = var.services

  security_group_id            = var.node_security_group_id
  referenced_security_group_id = aws_security_group.alb.id
  ip_protocol                  = "tcp"
  from_port                    = each.value.node_port
  to_port                      = each.value.node_port
  description                  = "ALB to ${each.key}-service node port"
}

resource "aws_lb_listener" "https" {
  load_balancer_arn = aws_lb.main.arn
  port              = 443
  protocol          = "HTTPS"
  ssl_policy        = "ELBSecurityPolicy-TLS13-1-2-2021-06"
  certificate_arn   = var.certificate_arn

  # Anything that is not a known service with the shared secret is refused.
  default_action {
    type = "fixed-response"
    fixed_response {
      content_type = "text/plain"
      message_body = "Forbidden"
      status_code  = "403"
    }
  }
}

# CloudFront names the service in X-Cog-Service; the rule forwards it only with the secret.
resource "aws_lb_listener_rule" "service" {
  for_each = var.services

  listener_arn = aws_lb_listener.https.arn
  priority     = (index(local.service_names, each.key) + 1) * 10

  action {
    type             = "forward"
    target_group_arn = aws_lb_target_group.service[each.key].arn
  }

  condition {
    http_header {
      http_header_name = "X-Cog-Service"
      values           = [each.key]
    }
  }

  condition {
    http_header {
      http_header_name = "X-Origin-Verify"
      values           = [var.origin_verify_secret]
    }
  }
}

output "alb_arn" { value = aws_lb.main.arn }
output "alb_dns_name" { value = aws_lb.main.dns_name }
output "alb_sg_id" { value = aws_security_group.alb.id }
