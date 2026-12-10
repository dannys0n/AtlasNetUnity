resource "aws_lb" "soccer" {
  name                             = local.name
  load_balancer_type               = "network"
  subnets                          = [for subnet in aws_subnet.public : subnet.id]
  security_groups                  = concat([aws_security_group.ingress.id], values(aws_security_group.cloudfront)[*].id)
  enable_cross_zone_load_balancing = true
}

resource "aws_security_group" "ingress" {
  name   = "${local.name}-ingress"
  vpc_id = aws_vpc.demo.id
  egress {
    from_port   = 0
    to_port     = 0
    protocol    = "-1"
    cidr_blocks = [aws_vpc.demo.cidr_block]
  }
}

resource "aws_vpc_security_group_ingress_rule" "public" {
  for_each          = local.listeners
  security_group_id = aws_security_group.ingress.id
  cidr_ipv4         = each.key == "native" ? "0.0.0.0/0" : var.api_cidr
  ip_protocol       = lower(each.value.protocol)
  from_port         = each.value.port
  to_port           = each.value.port
}

variable "enable_cloudfront_ingress" {
  type        = bool
  description = "Allow CloudFront to reach the Soccer web and WebSocket listeners."
  default     = true
}

data "aws_ec2_managed_prefix_list" "cloudfront" {
  count = var.enable_cloudfront_ingress ? 1 : 0
  name  = "com.amazonaws.global.cloudfront.origin-facing"
}

locals {
  cloudfront_ports = var.enable_cloudfront_ingress ? {
    web       = local.listeners.web.port
    websocket = local.listeners.websocket.port
  } : {}
}

# The CloudFront prefix list consumes 55 rule slots, so each port has its own group.
resource "aws_security_group" "cloudfront" {
  for_each = local.cloudfront_ports
  name     = "${local.name}-cloudfront-${each.key}"
  vpc_id   = aws_vpc.demo.id
}

resource "aws_vpc_security_group_ingress_rule" "cloudfront" {
  for_each          = local.cloudfront_ports
  security_group_id = aws_security_group.cloudfront[each.key].id
  prefix_list_id    = data.aws_ec2_managed_prefix_list.cloudfront[0].id
  ip_protocol       = "tcp"
  from_port         = each.value
  to_port           = each.value
}

locals {
  controller_health_node_port = 30590
  listeners = {
    web       = { port = 8094, node_port = 30094, protocol = "TCP" }
    websocket = { port = 5921, node_port = 30592, protocol = "TCP" }
    native    = { port = 5919, node_port = 30591, protocol = "UDP" }
  }
}

resource "aws_lb_target_group" "soccer" {
  for_each = local.listeners
  name     = "atlasnet-eks-${each.key}"
  port     = each.value.node_port
  protocol = each.value.protocol
  vpc_id   = aws_vpc.demo.id
  health_check {
    protocol = "TCP"
    port     = tostring(local.controller_health_node_port)
  }
}

resource "aws_lb_listener" "soccer" {
  for_each          = local.listeners
  load_balancer_arn = aws_lb.soccer.arn
  port              = each.value.port
  protocol          = each.value.protocol
  default_action {
    type             = "forward"
    target_group_arn = aws_lb_target_group.soccer[each.key].arn
  }
}

resource "aws_autoscaling_attachment" "soccer" {
  for_each               = local.listeners
  autoscaling_group_name = aws_eks_node_group.shards.resources[0].autoscaling_groups[0].name
  lb_target_group_arn    = aws_lb_target_group.soccer[each.key].arn
}

resource "aws_vpc_security_group_ingress_rule" "soccer" {
  for_each                     = local.listeners
  security_group_id            = aws_eks_cluster.demo.vpc_config[0].cluster_security_group_id
  referenced_security_group_id = aws_security_group.ingress.id
  ip_protocol                  = lower(each.value.protocol)
  from_port                    = each.value.node_port
  to_port                      = each.value.node_port
}

# The load balancer probes the AtlasNet controller even for native-only releases.
resource "aws_vpc_security_group_ingress_rule" "controller_health" {
  security_group_id            = aws_eks_cluster.demo.vpc_config[0].cluster_security_group_id
  referenced_security_group_id = aws_security_group.ingress.id
  ip_protocol                  = "tcp"
  from_port                    = local.controller_health_node_port
  to_port                      = local.controller_health_node_port
}

output "cloudfront_ingress_enabled" {
  value = var.enable_cloudfront_ingress
}

output "join_dns" {
  value = aws_lb.soccer.dns_name
}
