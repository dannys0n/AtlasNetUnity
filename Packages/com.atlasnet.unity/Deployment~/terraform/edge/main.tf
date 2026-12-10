terraform {
  required_providers {
    aws = {
      source  = "hashicorp/aws"
      version = "~> 6.0"
    }
  }
}

provider "aws" {
  region              = "us-east-2"
  profile             = var.aws_profile
  allowed_account_ids = var.aws_account_id == null ? null : [var.aws_account_id]
}

variable "aws_profile" {
  type    = string
  default = "default"
}

variable "aws_account_id" {
  type    = string
  default = null
}

variable "origin_hostname" {
  type        = string
  description = "Current AtlasNet Soccer load balancer DNS name, without scheme or port."
}

locals {
  origins = {
    web       = 8094
    websocket = 5921
  }
  caching_disabled = "4135ea2d-6df8-44a3-9df3-4b5a84be39ad"
}

resource "aws_cloudfront_distribution" "soccer" {
  enabled         = true
  comment         = "AtlasNet Soccer public HTTPS"
  is_ipv6_enabled = true
  price_class     = "PriceClass_100"
  http_version    = "http2"

  dynamic "origin" {
    for_each = local.origins
    content {
      origin_id   = origin.key
      domain_name = var.origin_hostname
      custom_origin_config {
        http_port              = origin.value
        https_port             = 443
        origin_protocol_policy = "http-only"
        origin_ssl_protocols   = ["TLSv1.2"]
      }
    }
  }

  default_cache_behavior {
    target_origin_id       = "web"
    viewer_protocol_policy = "redirect-to-https"
    allowed_methods        = ["GET", "HEAD"]
    cached_methods         = ["GET", "HEAD"]
    cache_policy_id        = local.caching_disabled
    compress               = true
  }

  ordered_cache_behavior {
    path_pattern             = "/atlasnet"
    target_origin_id         = "websocket"
    viewer_protocol_policy   = "https-only"
    allowed_methods          = ["GET", "HEAD"]
    cached_methods           = ["GET", "HEAD"]
    cache_policy_id          = local.caching_disabled
    origin_request_policy_id = "b689b0a8-53d0-40ab-baf2-68738e2966ac"
  }

  restrictions {
    geo_restriction {
      restriction_type = "none"
    }
  }

  viewer_certificate {
    cloudfront_default_certificate = true
  }
}

output "join_url" {
  value = "https://${aws_cloudfront_distribution.soccer.domain_name}/"
}

output "origin_hostname" {
  value = var.origin_hostname
}
