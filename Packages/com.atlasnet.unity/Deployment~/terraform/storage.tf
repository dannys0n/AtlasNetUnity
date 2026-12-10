resource "aws_efs_file_system" "claims" {
  encrypted = true
  tags      = { Name = local.name }
}

resource "aws_security_group" "claims" {
  name   = "${local.name}-efs"
  vpc_id = aws_vpc.demo.id
  ingress {
    from_port       = 2049
    to_port         = 2049
    protocol        = "tcp"
    security_groups = [aws_eks_cluster.demo.vpc_config[0].cluster_security_group_id]
  }
}

resource "aws_efs_mount_target" "claims" {
  for_each        = aws_subnet.public
  file_system_id  = aws_efs_file_system.claims.id
  subnet_id       = each.value.id
  security_groups = [aws_security_group.claims.id]
}

# The CSI node mount helper uses these read-only lookups when EFS DNS has not propagated.
resource "aws_iam_role_policy" "efs_mount_lookup" {
  name = "efs-mount-lookup"
  role = aws_iam_role.node.name
  policy = jsonencode({
    Version = "2012-10-17"
    Statement = [
      {
        Effect   = "Allow"
        Action   = "elasticfilesystem:DescribeMountTargets"
        Resource = aws_efs_file_system.claims.arn
      },
      {
        Effect   = "Allow"
        Action   = "ec2:DescribeAvailabilityZones"
        Resource = "*"
      }
    ]
  })
}

resource "aws_eks_addon" "efs" {
  cluster_name = aws_eks_cluster.demo.name
  addon_name   = "aws-efs-csi-driver"
  depends_on   = [aws_eks_node_group.shards, aws_eks_pod_identity_association.efs, aws_iam_role_policy.efs_mount_lookup]
}

resource "aws_eks_addon" "identity" {
  cluster_name = aws_eks_cluster.demo.name
  addon_name   = "eks-pod-identity-agent"
}

resource "aws_iam_role" "efs" {
  name = "${local.name}-efs-csi"
  assume_role_policy = jsonencode({
    Version = "2012-10-17"
    Statement = [{
      Effect    = "Allow"
      Action    = ["sts:AssumeRole", "sts:TagSession"]
      Principal = { Service = "pods.eks.amazonaws.com" }
    }]
  })
}

resource "aws_iam_role_policy_attachment" "efs" {
  role       = aws_iam_role.efs.name
  policy_arn = "arn:aws:iam::aws:policy/service-role/AmazonEFSCSIDriverPolicy"
}

resource "aws_eks_pod_identity_association" "efs" {
  cluster_name    = aws_eks_cluster.demo.name
  namespace       = "kube-system"
  service_account = "efs-csi-controller-sa"
  role_arn        = aws_iam_role.efs.arn
  depends_on      = [aws_eks_addon.identity, aws_iam_role_policy_attachment.efs]
}

output "claim_file_system" {
  value = aws_efs_file_system.claims.id
}
