terraform {
  required_providers {
    aws = { source = "hashicorp/aws", version = "~> 5.0" }
  }
}

variable "project" { type = string }
variable "environment" { type = string }
variable "app_name" { type = string }
variable "domain_name" {
  type    = string
  default = ""
}

# Origins the SPA may call (its API gateway / ALB and SignalR hub), for the CSP connect-src.
variable "api_origins" {
  type    = list(string)
  default = []
}

# DNS name of the ALB (covered by the ALB's certificate) that API paths are sent to.
variable "api_origin_domain" {
  type    = string
  default = ""
}

# Shared secret sent to the ALB in X-Origin-Verify (see modules/alb).
variable "origin_verify_secret" {
  type      = string
  sensitive = true
  default   = ""
}

# The service this SPA's /api/* goes to (betting, accounts, ...). /api/auth* always goes to
# auth. Empty: the SPA has no API routes.
variable "api_service" {
  type    = string
  default = ""
}

# More API paths, before /api/*. rewrite_from/rewrite_to replace a path prefix before the
# request leaves CloudFront (betting-ui: /accounts-api/x -> accounts-service /api/x).
variable "extra_api_routes" {
  type = list(object({
    path_pattern = string
    service      = string
    rewrite_from = optional(string)
    rewrite_to   = optional(string)
  }))
  default = []
}

locals {
  name        = "${var.project}-${var.environment}-${var.app_name}"
  bucket_name = "${local.name}-frontend"

  # Same routes as the demo nginx (demo/nginx/<app>-ui.conf), in match order.
  api_routes = concat(
    var.api_service == "" ? [] : [{ path_pattern = "/api/auth*", service = "auth", rewrite_from = null, rewrite_to = null }],
    [for r in var.extra_api_routes : { path_pattern = r.path_pattern, service = r.service, rewrite_from = r.rewrite_from, rewrite_to = r.rewrite_to }],
    var.api_service == "" ? [] : [{ path_pattern = "/api/*", service = var.api_service, rewrite_from = null, rewrite_to = null }],
  )
  api_services = toset([for r in local.api_routes : r.service])
  rewrites     = { for i, r in local.api_routes : tostring(i) => r if r.rewrite_from != null }
}

# API responses are never cached, and every viewer header (Authorization included) but Host
# is passed on.
data "aws_cloudfront_cache_policy" "disabled" {
  name = "Managed-CachingDisabled"
}

data "aws_cloudfront_origin_request_policy" "all_viewer_except_host" {
  name = "Managed-AllViewerExceptHostHeader"
}

# SPA routing: a path whose last segment has no file extension is an app route and gets
# index.html. Done per request on the S3 behaviour only, so API errors (a 404 from a
# service) reach the app as they are; a distribution-wide error page would replace them.
resource "aws_cloudfront_function" "spa_routes" {
  name    = "${local.name}-spa-routes"
  runtime = "cloudfront-js-2.0"
  comment = "Serve index.html for SPA routes"
  publish = true
  code    = <<-EOT
    function handler(event) {
      var request = event.request;
      var lastSegment = request.uri.split('/').pop();
      if (lastSegment.indexOf('.') === -1) {
        request.uri = '/index.html';
      }
      return request;
    }
  EOT
}

resource "aws_cloudfront_function" "rewrite" {
  for_each = local.rewrites

  name    = "${local.name}-rewrite-${each.key}"
  runtime = "cloudfront-js-2.0"
  comment = "Rewrite ${each.value.rewrite_from} to ${each.value.rewrite_to}"
  publish = true
  code    = <<-EOT
    var FROM = ${jsonencode(each.value.rewrite_from)};
    var TO = ${jsonencode(each.value.rewrite_to)};
    function handler(event) {
      var request = event.request;
      if (request.uri.indexOf(FROM) === 0) {
        request.uri = TO + request.uri.substring(FROM.length);
      }
      return request;
    }
  EOT
}

resource "aws_s3_bucket" "frontend" {
  bucket        = local.bucket_name
  force_destroy = var.environment != "prod"
  tags          = { Name = local.bucket_name, App = var.app_name }
}

resource "aws_s3_bucket_public_access_block" "frontend" {
  bucket                  = aws_s3_bucket.frontend.id
  block_public_acls       = true
  block_public_policy     = true
  ignore_public_acls      = true
  restrict_public_buckets = true
}

resource "aws_cloudfront_origin_access_control" "main" {
  name                              = "${local.name}-oac"
  description                       = "OAC for ${local.name}"
  origin_access_control_origin_type = "s3"
  signing_behavior                  = "always"
  signing_protocol                  = "sigv4"
}

# Security headers on every response (review finding #19): HSTS, a strict CSP for a
# same-origin SPA, no framing, no MIME sniffing and a conservative referrer policy.
resource "aws_cloudfront_response_headers_policy" "security" {
  name    = "${local.name}-security-headers"
  comment = "Security headers for ${local.name}"

  security_headers_config {
    strict_transport_security {
      access_control_max_age_sec = 63072000
      include_subdomains         = true
      preload                    = true
      override                   = true
    }
    content_security_policy {
      content_security_policy = join("; ", [
        "default-src 'self'",
        "script-src 'self'",
        "style-src 'self' 'unsafe-inline'",
        "img-src 'self' data:",
        "font-src 'self' data:",
        "connect-src ${join(" ", concat(["'self'"], var.api_origins, [for o in var.api_origins : replace(o, "https://", "wss://")]))}",
        "frame-ancestors 'none'",
        "base-uri 'self'",
        "form-action 'self'",
        "object-src 'none'",
      ])
      override = true
    }
    frame_options {
      frame_option = "DENY"
      override     = true
    }
    content_type_options {
      override = true
    }
    referrer_policy {
      referrer_policy = "strict-origin-when-cross-origin"
      override        = true
    }
    xss_protection {
      protection = true
      mode_block = true
      override   = true
    }
  }
}

resource "aws_cloudfront_distribution" "main" {
  enabled             = true
  default_root_object = "index.html"
  price_class         = "PriceClass_100"

  origin {
    domain_name              = aws_s3_bucket.frontend.bucket_regional_domain_name
    origin_id                = "s3-${local.bucket_name}"
    origin_access_control_id = aws_cloudfront_origin_access_control.main.id
  }

  # One origin per service, all on the ALB; the header tells the ALB which service.
  dynamic "origin" {
    for_each = local.api_services
    content {
      domain_name = var.api_origin_domain
      origin_id   = "api-${origin.value}"

      custom_origin_config {
        http_port              = 80
        https_port             = 443
        origin_protocol_policy = "https-only"
        origin_ssl_protocols   = ["TLSv1.2"]
      }

      custom_header {
        name  = "X-Cog-Service"
        value = origin.value
      }

      custom_header {
        name  = "X-Origin-Verify"
        value = var.origin_verify_secret
      }
    }
  }

  dynamic "ordered_cache_behavior" {
    for_each = local.api_routes
    content {
      path_pattern               = ordered_cache_behavior.value.path_pattern
      target_origin_id           = "api-${ordered_cache_behavior.value.service}"
      allowed_methods            = ["DELETE", "GET", "HEAD", "OPTIONS", "PATCH", "POST", "PUT"]
      cached_methods             = ["GET", "HEAD"]
      viewer_protocol_policy     = "https-only"
      compress                   = true
      cache_policy_id            = data.aws_cloudfront_cache_policy.disabled.id
      origin_request_policy_id   = data.aws_cloudfront_origin_request_policy.all_viewer_except_host.id
      response_headers_policy_id = aws_cloudfront_response_headers_policy.security.id

      dynamic "function_association" {
        for_each = ordered_cache_behavior.value.rewrite_from == null ? [] : [ordered_cache_behavior.key]
        content {
          event_type   = "viewer-request"
          function_arn = aws_cloudfront_function.rewrite[tostring(function_association.value)].arn
        }
      }
    }
  }

  default_cache_behavior {
    allowed_methods            = ["GET", "HEAD", "OPTIONS"]
    cached_methods             = ["GET", "HEAD"]
    target_origin_id           = "s3-${local.bucket_name}"
    viewer_protocol_policy     = "redirect-to-https"
    compress                   = true
    response_headers_policy_id = aws_cloudfront_response_headers_policy.security.id

    forwarded_values {
      query_string = false
      cookies { forward = "none" }
    }

    function_association {
      event_type   = "viewer-request"
      function_arn = aws_cloudfront_function.spa_routes.arn
    }

    min_ttl     = 0
    default_ttl = 86400
    max_ttl     = 31536000
  }

  restrictions {
    geo_restriction { restriction_type = "none" }
  }

  viewer_certificate {
    cloudfront_default_certificate = true
  }

  tags = { Name = local.name, App = var.app_name }

  lifecycle {
    precondition {
      condition     = length(local.api_routes) == 0 || (var.api_origin_domain != "" && var.origin_verify_secret != "")
      error_message = "API routes need api_origin_domain and origin_verify_secret."
    }
  }
}

data "aws_iam_policy_document" "s3_cloudfront" {
  statement {
    principals {
      type        = "Service"
      identifiers = ["cloudfront.amazonaws.com"]
    }
    actions   = ["s3:GetObject"]
    resources = ["${aws_s3_bucket.frontend.arn}/*"]
    condition {
      test     = "StringEquals"
      variable = "AWS:SourceArn"
      values   = [aws_cloudfront_distribution.main.arn]
    }
  }
}

resource "aws_s3_bucket_policy" "frontend" {
  bucket = aws_s3_bucket.frontend.id
  policy = data.aws_iam_policy_document.s3_cloudfront.json
}

output "bucket_name" { value = aws_s3_bucket.frontend.id }
output "cloudfront_domain" { value = aws_cloudfront_distribution.main.domain_name }
output "cloudfront_id" { value = aws_cloudfront_distribution.main.id }
