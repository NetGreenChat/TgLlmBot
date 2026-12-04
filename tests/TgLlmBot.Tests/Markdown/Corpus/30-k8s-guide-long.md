# Подробное руководство по Kubernetes

## 1. Введение и архитектура

Kubernetes (K8s) — это open-source платформа для автоматизации развёртывания, масштабирования и управления контейнеризированными приложениями. Изначально разработанная Google и переданная фонду CNCF, Kubernetes стал де-факто стандартом в мире оркестрации контейнеров.

### 1.1 Архитектура кластера

Кластер Kubernetes состоит из **контрольной плоскости** (control plane) и **нод** (nodes):

**Компоненты контрольной плоскости:**
- **kube-apiserver** — фронтенд для взаимодействия с кластером; exposes the Kubernetes API
- **etcd** — распределённое хранилище键-value для всех данных кластера
- **kube-scheduler** — назначает поды на ноды
- **kube-controller-manager** — запускает контроллеры (node, replication, endpoint и др.)
- **cloud-controller-manager** — интеграция с облачными провайдерами

**Компоненты ноды:**
- **kubelet** — агент,running на каждой ноде, communucates с API server
- **kube-proxy** — сетевой прокси, обрабатывающий правила service network
- **Container Runtime** — containerd, CRI-O или другой рантайм

### 1.2 Основные концепции

| Концепция | Описание |
|-----------|----------|
| Pod | Минимальная исполняемая единица, группа из одного или более контейнеров |
| Deployment | Объект для декларативного обновления подов |
| Service | Абстракция сети, определяющая логический набор подов |
| Namespace | Логическое разделение кластера на группы ресурсов |
| ConfigMap | Хранение конфигурационных данных в виде пар ключ-значение |
| Secret | Хранение конфиденциальных данных |
| Volume | Хранилище, доступное контейнерам в поде |
| Ingress | Управление внешним доступом к сервисам на уровне L7 |

---

## 2. Базовые объекты Kubernetes

### 2.1 Pod

Pod — это минимальный деплойбл-объект в Kubernetes. Под содержит один или более контейнеров, которые разделяют сетевое пространство имён и тома.

```yaml
apiVersion: v1
kind: Pod
metadata:
  name: nginx-pod
  labels:
    app: nginx
    environment: production
  annotations:
    description: "Main nginx pod"
spec:
  containers:
    - name: nginx
      image: nginx:1.25-alpine
      ports:
        - containerPort: 80
          protocol: TCP
      resources:
        requests:
          memory: "64Mi"
          cpu: "250m"
        limits:
          memory: "128Mi"
          cpu: "500m"
      livenessProbe:
        httpGet:
          path: /
          port: 80
        initialDelaySeconds: 15
        periodSeconds: 20
      readinessProbe:
        httpGet:
          path: /
          port: 80
        initialDelaySeconds: 5
        periodSeconds: 10
      volumeMounts:
        - name: html-volume
          mountPath: /usr/share/nginx/html
          readOnly: true
  volumes:
    - name: html-volume
      configMap:
        name: website-config
  restartPolicy: Always
  nodeSelector:
    disktype: ssd
  tolerations:
    - key: "dedicated"
      operator: "Equal"
      value: "gpu"
      effect: "NoSchedule"
```

### 2.2 Deployment

Deployment предоставляет декларативный способ определения состояния Pod'ов и ReplicaSet'ов:

```yaml
apiVersion: apps/v1
kind: Deployment
metadata:
  name: web-application
  namespace: production
  labels:
    app: web
    version: v1.2.0
spec:
  replicas: 3
  revisionHistoryLimit: 10
  strategy:
    type: RollingUpdate
    rollingUpdate:
      maxSurge: 1
      maxUnavailable: 0
  selector:
    matchLabels:
      app: web
  template:
    metadata:
      labels:
        app: web
        version: v1.2.0
    spec:
      affinity:
        podAntiAffinity:
          preferredDuringSchedulingIgnoredDuringExecution:
            - weight: 100
              podAffinityTerm:
                labelSelector:
                  matchExpressions:
                    - key: app
                      operator: In
                      values:
                        - web
                topologyKey: kubernetes.io/hostname
      containers:
        - name: app
          image: myregistry.io/web-app:v1.2.0
          ports:
            - containerPort: 8080
          env:
            - name: DATABASE_URL
              valueFrom:
                secretKeyRef:
                  name: db-credentials
                  key: url
            - name: LOG_LEVEL
              valueFrom:
                configMapKeyRef:
                  name: app-config
                  key: log_level
          resources:
            requests:
              memory: "256Mi"
              cpu: "500m"
            limits:
              memory: "512Mi"
              cpu: "1000m"
```

### 2.3 Service

Сервисы обеспечивают стабильную сетевую точку доступа к поду:

```yaml
apiVersion: v1
kind: Service
metadata:
  name: web-service
  namespace: production
spec:
  type: ClusterIP
  selector:
    app: web
  ports:
    - name: http
      protocol: TCP
      port: 80
      targetPort: 8080
    - name: metrics
      protocol: TCP
      port: 9090
      targetPort: 9090
---
apiVersion: v1
kind: Service
metadata:
  name: web-service-nodeport
spec:
  type: NodePort
  selector:
    app: web
  ports:
    - port: 8080
      targetPort: 8080
      nodePort: 30080
---
apiVersion: v1
kind: Service
metadata:
  name: web-service-lb
  annotations:
    service.beta.kubernetes.io/aws-load-balancer-type: "nlb"
spec:
  type: LoadBalancer
  externalTrafficPolicy: Local
  selector:
    app: web
  ports:
    - port: 443
      targetPort: 8080
```

---

## 3. Конфигурация и хранилище

### 3.1 ConfigMap и Secret

```yaml
apiVersion: v1
kind: ConfigMap
metadata:
  name: app-config
data:
  app.properties: |
    server.port=8080
    server.timeout=30
    database.pool.size=10
  log_level: "info"
  feature_flags: "dark_mode=true,beta_features=false"
---
apiVersion: v1
kind: Secret
metadata:
  name: db-credentials
type: Opaque
data:
  username: YWRtaW4=        # admin
  password: cGFzc3dvcmQxMjM=  # password123
---
apiVersion: v1
kind: Secret
metadata:
  name: tls-secret
type: kubernetes.io/tls
data:
  tls.crt: LS0tLS1CRUdJTi...
  tls.key: LS0tLS1CRUdJTi...
```

### 3.2 PersistentVolume и PersistentVolumeClaim

```yaml
apiVersion: v1
kind: PersistentVolume
metadata:
  name: app-pv
spec:
  capacity:
    storage: 10Gi
  accessModes:
    - ReadWriteOnce
    - ReadWriteMany
  persistentVolumeReclaimPolicy: Retain
  storageClassName: fast-ssd
  local:
    path: /mnt/data/app
  nodeAffinity:
    required:
      nodeSelectorTerms:
        - matchExpressions:
            - key: kubernetes.io/hostname
              operator: In
              values:
                - node-1
---
apiVersion: v1
kind: PersistentVolumeClaim
metadata:
  name: app-pvc
  namespace: production
spec:
  accessModes:
    - ReadWriteOnce
  storageClassName: fast-ssd
  resources:
    requests:
      storage: 5Gi
  volumeName: app-pv
---
apiVersion: storage.k8s.io/v1
kind: StorageClass
metadata:
  name: fast-ssd
provisioner: kubernetes.io/aws-ebs
parameters:
  type: gp3
  iops: "3000"
  throughput: "150"
reclaimPolicy: Delete
allowVolumeExpansion: true
volumeBindingMode: WaitForFirstConsumer
```

---

## 4. Сетевинг и Ingress

### 4.1 Ingress

```yaml
apiVersion: networking.k8s.io/v1
kind: Ingress
metadata:
  name: main-ingress
  namespace: production
  annotations:
    nginx.ingress.kubernetes.io/rewrite-target: /
    nginx.ingress.kubernetes.io/ssl-redirect: "true"
    nginx.ingress.kubernetes.io/rate-limit: "100"
    cert-manager.io/cluster-issuer: letsencrypt-prod
spec:
  ingressClassName: nginx
  tls:
    - hosts:
        - app.example.com
        - api.example.com
      secretName: app-tls
  rules:
    - host: app.example.com
      http:
        paths:
          - path: /
            pathType: Prefix
            backend:
              service:
                name: web-service
                port:
                  number: 80
    - host: api.example.com
      http:
        paths:
          - path: /v1
            pathType: Prefix
            backend:
              service:
                name: api-service
                port:
                  number: 8080
```

### 4.2 NetworkPolicy

```yaml
apiVersion: networking.k8s.io/v1
kind: NetworkPolicy
metadata:
  name: app-network-policy
  namespace: production
spec:
  podSelector:
    matchLabels:
      app: web
  policyTypes:
    - Ingress
    - Egress
  ingress:
    - from:
        - podSelector:
            matchLabels:
              role: frontend
        - namespaceSelector:
            matchLabels:
              name: monitoring
      ports:
        - protocol: TCP
          port: 8080
  egress:
    - to:
        - podSelector:
            matchLabels:
              app: database
      ports:
        - protocol: TCP
          port: 5432
    - to:
        - ipBlock:
            cidr: 0.0.0.0/0
            except:
              - 10.0.0.0/8
      ports:
        - protocol: TCP
          port: 443
```

---

## 5. RBAC и безопасность

### 5.1 ServiceAccount, Role, RoleBinding

```yaml
apiVersion: v1
kind: ServiceAccount
metadata:
  name: app-service-account
  namespace: production
automountServiceAccountToken: false
---
apiVersion: rbac.authorization.k8s.io/v1
kind: Role
metadata:
  name: app-role
  namespace: production
rules:
  - apiGroups: [""]
    resources: ["configmaps", "secrets"]
    verbs: ["get", "list", "watch"]
  - apiGroups: ["apps"]
    resources: ["deployments"]
    verbs: ["get", "list"]
    resourceNames: ["web-application"]
  - apiGroups: [""]
    resources: ["pods/log"]
    verbs: ["get"]
---
apiVersion: rbac.authorization.k8s.io/v1
kind: RoleBinding
metadata:
  name: app-role-binding
  namespace: production
roleRef:
  apiGroup: rbac.authorization.k8s.io
  kind: Role
  name: app-role
subjects:
  - kind: ServiceAccount
    name: app-service-account
    namespace: production
---
apiVersion: rbac.authorization.k8s.io/v1
kind: ClusterRole
metadata:
  name: node-reader
rules:
  - apiGroups: [""]
    resources: ["nodes"]
    verbs: ["get", "list", "watch"]
  - apiGroups: [""]
    resources: ["namespaces"]
    verbs: ["list"]
```

### 5.2 Pod Security Standards

```yaml
apiVersion: v1
kind: Namespace
metadata:
  name: secure-app
  labels:
    pod-security.kubernetes.io/enforce: restricted
    pod-security.kubernetes.io/audit: restricted
    pod-security.kubernetes.io/warn: restricted
```

---

## 6. Ресурсы, масштабирование и автопилот

### 6.1 ResourceQuota и LimitRange

```yaml
apiVersion: v1
kind: ResourceQuota
metadata:
  name: compute-quota
  namespace: production
spec:
  hard:
    requests.cpu: "10"
    requests.memory: 20Gi
    limits.cpu: "20"
    limits.memory: 40Gi
    pods: "50"
    services: "20"
    persistentvolumeclaims: "10"
---
apiVersion: v1
kind: LimitRange
metadata:
  name: default-limits
  namespace: production
spec:
  limits:
    - default:
        memory: "512Mi"
        cpu: "1000m"
      defaultRequest:
        memory: "256Mi"
        cpu: "500m"
      type: Container
    - max:
        memory: "2Gi"
        cpu: "2000m"
      min:
        memory: "64Mi"
        cpu: "100m"
      type: Container
```

### 6.2 HPA (Horizontal Pod Autoscaler)

```yaml
apiVersion: autoscaling/v2
kind: HorizontalPodAutoscaler
metadata:
  name: web-hpa
  namespace: production
spec:
  scaleTargetRef:
    apiVersion: apps/v1
    kind: Deployment
    name: web-application
  minReplicas: 3
  maxReplicas: 20
  metrics:
    - type: Resource
      resource:
        name: cpu
        target:
          type: Utilization
          averageUtilization: 70
    - type: Resource
      resource:
        name: memory
        target:
          type: AverageValue
          averageValue: "512Mi"
    - type: Pods
      pods:
        metric:
          name: http_requests_per_second
        target:
          type: AverageValue
          averageValue: "1000"
  behavior:
    scaleUp:
      stabilizationWindowSeconds: 60
      policies:
        - type: Percent
          value: 100
          periodSeconds: 30
    scaleDown:
      stabilizationWindowSeconds: 300
      policies:
        - type: Pods
          value: 2
          periodSeconds: 60
```

### 6.3 VPA (Vertical Pod Autoscaler)

```yaml
apiVersion: autoscaling.k8s.io/v1
kind: VerticalPodAutoscaler
metadata:
  name: web-vpa
  namespace: production
spec:
  targetRef:
    apiVersion: apps/v1
    kind: Deployment
    name: web-application
  updatePolicy:
    updateMode: "Auto"
  resourcePolicy:
    containerPolicies:
      - containerName: app
        minAllowed:
          cpu: "100m"
          memory: "128Mi"
        maxAllowed:
          cpu: "2000m"
          memory: "2Gi"
        controlledResources: ["cpu", "memory"]
```

---

## 7. StatefulSet и работа со стейтфул-нагрузкой

```yaml
apiVersion: apps/v1
kind: StatefulSet
metadata:
  name: postgres
  namespace: database
spec:
  serviceName: postgres-headless
  replicas: 3
  podManagementPolicy: OrderedReady
  updateStrategy:
    type: RollingUpdate
    rollingUpdate:
      partition: 0
  selector:
    matchLabels:
      app: postgres
  template:
    metadata:
      labels:
        app: postgres
    spec:
      terminationGracePeriodSeconds: 120
      containers:
        - name: postgres
          image: postgres:16-alpine
          ports:
            - containerPort: 5432
          env:
            - name: POSTGRES_DB
              value: "appdb"
            - name: POSTGRES_USER
              valueFrom:
                secretKeyRef:
                  name: postgres-credentials
                  key: username
            - name: POSTGRES_PASSWORD
              valueFrom:
                secretKeyRef:
                  name: postgres-credentials
                  key: password
            - name: PGDATA
              value: /var/lib/postgresql/data/pgdata
          resources:
            requests:
              memory: "1Gi"
              cpu: "1000m"
            limits:
              memory: "2Gi"
              cpu: "2000m"
          volumeMounts:
            - name: data
              mountPath: /var/lib/postgresql/data
            - name: config
              mountPath: /etc/postgresql
          livenessProbe:
            exec:
              command:
                - pg_isready
                - -U
                - postgres
            initialDelaySeconds: 30
            periodSeconds: 10
          readinessProbe:
            exec:
              command:
                - pg_isready
                - -U
                - postgres
            initialDelaySeconds: 5
            periodSeconds: 5
  volumeClaimTemplates:
    - metadata:
        name: data
      spec:
        accessModes: ["ReadWriteOnce"]
        storageClassName: fast-ssd
        resources:
          requests:
            storage: 50Gi
---
apiVersion: v1
kind: Service
metadata:
  name: postgres-headless
  namespace: database
spec:
  clusterIP: None
  selector:
    app: postgres
  ports:
    - port: 5432
      targetPort: 5432
```

---

## 8. Job и CronJob

```yaml
apiVersion: batch/v1
kind: Job
metadata:
  name: db-migration
  namespace: production
spec:
  completions: 1
  parallelism: 1
  backoffLimit: 3
  activeDeadlineSeconds: 600
  ttlSecondsAfterFinished: 3600
  template:
    spec:
      restartPolicy: OnFailure
      containers:
        - name: migration
          image: myregistry.io/migrator:v2.1
          command: ["./migrate", "up"]
          env:
            - name: DATABASE_URL
              valueFrom:
                secretKeyRef:
                  name: db-credentials
                  key: url
          resources:
            requests:
              memory: "128Mi"
              cpu: "200m"
---
apiVersion: batch/v1
kind: CronJob
metadata:
  name: backup-database
  namespace: database
spec:
  schedule: "0 2 * * *"
  timeZone: "Europe/Moscow"
  concurrencyPolicy: Forbid
  successfulJobsHistoryLimit: 3
  failedJobsHistoryLimit: 3
  startingDeadlineSeconds: 300
  jobTemplate:
    spec:
      backoffLimit: 2
      activeDeadlineSeconds: 3600
      template:
        spec:
          restartPolicy: OnFailure
          serviceAccountName: backup-sa
          containers:
            - name: backup
              image: postgres:16-alpine
              command:
                - /bin/sh
                - -c
                - |
                  pg_dump -h postgres-0.postgres-headless -U postgres appdb | \
                  gzip > /backups/backup-$(date +%Y%m%d-%H%M%S).sql.gz
              volumeMounts:
                - name: backup-storage
                  mountPath: /backups
          volumes:
            - name: backup-storage
              persistentVolumeClaim:
                claimName: backup-pvc
```

---

## 9. DaemonSet

```yaml
apiVersion: apps/v1
kind: DaemonSet
metadata:
  name: node-exporter
  namespace: monitoring
spec:
  selector:
    matchLabels:
      app: node-exporter
  updateStrategy:
    type: RollingUpdate
    rollingUpdate:
      maxUnavailable: 1
  template:
    metadata:
      labels:
        app: node-exporter
    spec:
      hostNetwork: true
      hostPID: true
      tolerations:
        - operator: Exists
          effect: NoSchedule
        - operator: Exists
          effect: NoExecute
      containers:
        - name: node-exporter
          image: prom/node-exporter:v1.7.0
          args:
            - --path.procfs=/host/proc
            - --path.sysfs=/host/sys
            - --collector.filesystem.mount-points-exclude=^/(sys|proc|dev|host|etc)($$|/)
          ports:
            - containerPort: 9100
              hostPort: 9100
              name: metrics
          resources:
            requests:
              memory: "32Mi"
              cpu: "100m"
            limits:
              memory: "64Mi"
              cpu: "200m"
          volumeMounts:
            - name: proc
              mountPath: /host/proc
              readOnly: true
            - name: sys
              mountPath: /host/sys
              readOnly: true
      volumes:
        - name: proc
          hostPath:
            path: /proc
        - name: sys
          hostPath:
            path: /sys
```

---

## 10. Helm и управление приложениями

### 10.1 Структура Helm-чарта

```
my-app/
├── Chart.yaml
├── values.yaml
├── values-production.yaml
├── templates/
│   ├── deployment.yaml
│   ├── service.yaml
│   ├── ingress.yaml
│   ├── configmap.yaml
│   ├── secret.yaml
│   ├── hpa.yaml
│   ├── servicemonitor.yaml
│   └── _helpers.tpl
└── charts/
```

### 10.2 Chart.yaml

```yaml
apiVersion: v2
name: my-app
description: A Helm chart for the web application
type: application
version: 1.5.0
appVersion: "2.3.1"
keywords:
  - web
  - api
maintainers:
  - name: DevOps Team
    email: devops@example.com
dependencies:
  - name: postgresql
    version: "12.x.x"
    repository: "https://charts.bitnami.com/bitnami"
    condition: postgresql.enabled
  - name: redis
    version: "18.x.x"
    repository: "https://charts.bitnami.com/bitnami"
    condition: redis.enabled
```

### 10.3 values.yaml

```yaml
replicaCount: 3

image:
  repository: myregistry.io/web-app
  tag: ""  # defaults to appVersion
  pullPolicy: IfNotPresent

service:
  type: ClusterIP
  port: 80
  targetPort: 8080

ingress:
  enabled: true
  className: nginx
  annotations:
    cert-manager.io/cluster-issuer: letsencrypt-prod
  hosts:
    - host: app.example.com
      paths:
        - path: /
          pathType: Prefix
  tls:
    - secretName: app-tls
      hosts:
        - app.example.com

resources:
  requests:
    memory: "256Mi"
    cpu: "250m"
  limits:
    memory: "512Mi"
    cpu: "1000m"

autoscaling:
  enabled: true
  minReplicas: 3
  maxReplicas: 15
  targetCPUUtilizationPercentage: 70

postgresql:
  enabled: true
  auth:
    database: appdb
    existingSecret: app-db-secret

redis:
  enabled: true
  architecture: replication
  auth:
    existingSecret: app-redis-secret

config:
  logLevel: info
  featureFlags:
    darkMode: true
    betaFeatures: false
```

---

## 11. Мониторинг и observability

### 11.1 ServiceMonitor (Prometheus Operator)

```yaml
apiVersion: monitoring.coreos.com/v1
kind: ServiceMonitor
metadata:
  name: web-app-monitor
  namespace: monitoring
  labels:
    release: prometheus
spec:
  selector:
    matchLabels:
      app: web
  endpoints:
    - port: metrics
      path: /metrics
      interval: 30s
      scrapeTimeout: 10s
      honorLabels: true
      relabelings:
        - sourceLabels: [__meta_kubernetes_pod_name]
          targetLabel: pod
  namespaceSelector:
    matchNames:
      - production
---
apiVersion: monitoring.coreos.com/v1
kind: PrometheusRule
metadata:
  name: app-alerts
  namespace: monitoring
spec:
  groups:
    - name: app.rules
      rules:
        - alert: HighErrorRate
          expr: |
            (
              sum(rate(http_requests_total{status=~"5.."}[5m])) by (service)
              /
              sum(rate(http_requests_total[5m])) by (service)
            ) > 0.05
          for: 5m
          labels:
            severity: warning
          annotations:
            summary: "High error rate on {{ $labels.service }}"
            description: "Error rate is above 5% for 5 minutes"
        - alert: PodCrashLooping
          expr: |
            rate(kube_pod_container_status_restarts_total[15m]) * 60 * 15 > 3
          for: 0m
          labels:
            severity: critical
          annotations:
            summary: "Pod {{ $labels.pod }} is crash looping"
```

---

## 12. Troubleshooting и отладка

### 12.1 Полезные команды

| Команда | Назначение |
|---------|------------|
| `kubectl get pods -A -o wide` | Все поды во всех namespace с дополнительной информацией |
| `kubectl describe pod <name>` | Детальная информация о поде и событиях |
| `kubectl logs <pod> -c <container> --previous` | Логи предыдущего instances контейнера |
| `kubectl exec -it <pod> -- /bin/sh` | Интерактивный вход в контейнер |
| `kubectl port-forward svc/<name> 8080:80` | Проброс порта до сервиса |
| `kubectl top nodes` | Использование ресурсов нодами |
| `kubectl top pods -A --sort-by=memory` | Поды, отсортированные по памяти |
| `kubectl rollout undo deployment/<name>` | Откат деплоймента |
| `kubectl rollout status deployment/<name>` | Статус rollout |
| `kubectl debug node/<node-name> -it --image=busybox` | Отладка ноды |
| `kubectl auth can-i --list` | Проверка прав текущего пользователя |
| `kubectl api-resources` | Список всех доступных типов ресурсов |
| `kubectl explain <resource>.spec.containers` | Справка по структуре ресурса |

### 12.2 Частые проблемы и решения

- **Pod в статусе ImagePullBackOff** — проверить image name, tag, imagePullSecrets, доступ к registry
- **CrashLoopBackOff** — проверить логи (`kubectl logs --previous`), exit code, resources limits
- **Pending** — не хватает ресурсов, нет подходящих нод (taints/tolerations, nodeSelector, affinity)
- **OOMKilled** — контейнер превысил memory limit; увеличить limits или найти утечку
- **Evicted** — давление на ноду (disk pressure, memory pressure); проверить `kubectl describe node`

---

## 13. Лучшие практики

### 13.1 Организация кластера

- Используйте namespaces для разделения окружений (dev, staging, production)
- Применяйте ResourceQuota и LimitRange во всех namespaces
- Включайте Pod Security Standards на уровне namespace
- Используйте сетевые политики (NetworkPolicy) по умолчанию deny-all
- Разделяйте кластеры по окружениям или используйте virtual clusters

### 13.2 Безопасность

- Никогда не храните секреты в открытом виде в git
- Используйте external-secrets или sealed-secrets для управления секретами
- Включайте audit logging
- Регулярно ротируйте сертификаты (cert-manager)
- Используйте RBAC с минимально необходимыми правами (principle of least privilege)
- Сканируйте образы на уязвимости (Trivy, Clair)

### 13.3 Надёжность

- Всегда задавайте requests и limits для контейнеров
- Настраивайте PodDisruptionBudget для критичных сервисов
- Используйте anti-affinity для распределения подов по нодам
- Реализуйте graceful shutdown (preStop hooks, terminationGracePeriodSeconds)
- Проводите chaos engineering для проверки устойчивости

---

## 14. Заключение

Kubernetes — это мощная, ноcomplexная платформа. Успешная эксплуатация требует понимания:

- Архитектуры кластера и его компонентов
- Декларативного подхода к управлению ресурсами
- Сетевинга и безопасности
- Мониторинга и observability
- Автоматизации через GitOps и CI/CD

Начинайте с простых деплоев, постепенно усложняя конфигурацию. Используйте managed-решения (EKS, GKE, AKS) для продакшена, если нет выделенной команды на поддержку кластера. Инвестируйте в инфраструктуру как код (Terraform + Helm/Kustomize) и автоматизацию тестирований.