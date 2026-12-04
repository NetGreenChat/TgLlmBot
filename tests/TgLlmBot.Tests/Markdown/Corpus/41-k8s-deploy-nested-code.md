# Деплой приложения в Kubernetes

1. **Подготовка манифеста Deployment**

   - Создайте файл `deployment.yaml` с описанием приложения:

     ```yaml
     apiVersion: apps/v1
     kind: Deployment
     metadata:
       name: my-app
     spec:
       replicas: 3
       selector:
         matchLabels:
           app: my-app
       template:
         metadata:
           labels:
             app: my-app
         spec:
           containers:
             - name: my-app
               image: my-registry/my-app:1.0.0
               ports:
                 - containerPort: 8080
               resources:
                 requests:
                   memory: "128Mi"
                   cpu: "250m"
                 limits:
                   memory: "256Mi"
                   cpu: "500m"
     ```

   - Примените манифест к кластеру:

     ```bash
     kubectl apply -f deployment.yaml
     ```

   - Проверьте, что поды перешли в статус `Running`:

     ```bash
     kubectl get deployments my-app
     kubectl get pods -l app=my-app
     ```

     Если поды находятся в статусе `CrashLoopBackOff` или `ImagePullBackOff`, examine логи и события:

     ```bash
     kubectl describe pod <pod-name>
     kubectl logs <pod-name> --previous
     ```

     Это поможет определить, связана ли проблема с образом контейнера, переменными окружения или ограничениями ресурсов.

2. **Создание Service**

   - Создайте файл `service.yaml` для внутреннего сетлевого доступа:

     ```yaml
     apiVersion: v1
     kind: Service
     metadata:
       name: my-app-svc
     spec:
       selector:
         app: my-app
       ports:
         - protocol: TCP
           port: 80
           targetPort: 8080
       type: ClusterIP
     ```

   - Примените и проверьте:

     ```bash
     kubectl apply -f service.yaml
     kubectl get svc my-app-svc
     ```

3. **Открытие наружного доступа через Ingress**

   - Создайте файл `ingress.yaml`:

     ```yaml
     apiVersion: networking.k8s.io/v1
     kind: Ingress
     metadata:
       name: my-app-ingress
       annotations:
         nginx.ingress.kubernetes.io/rewrite-target: /
     spec:
       rules:
         - host: my-app.example.com
           http:
             paths:
               - path: /
                 pathType: Prefix
                 backend:
                   service:
                     name: my-app-svc
                     port:
                       number: 80
     ```

   - Примените манифест:

     ```bash
     kubectl apply -f ingress.yaml
     ```

   - Убедитесь, что Ingress-контроллер активен и адрес присвоен:

     ```bash
     kubectl get ingress my-app-ingress
     ```

4. **Проверка работоспособности**

   - Выполните тестовый запрос изнутри кластера:

     ```bash
     kubectl run curl-test --rm -it --image=curlimages/curl --restart=Never -- \
       curl http://my-app-svc.default.svc.cluster.local:80
     ```

   - Проверьте распределение подов по нодам:

     ```bash
     kubectl get pods -l app=my-app -o wide
     ```

5. **Настройка автоскейлинга (HPA)**

   - Создайте HorizontalPodAutoscaler:

     ```yaml
     apiVersion: autoscaling/v2
     kind: HorizontalPodAutoscaler
     metadata:
       name: my-app-hpa
     spec:
       scaleTargetRef:
         apiVersion: apps/v1
         kind: Deployment
         name: my-app
       minReplicas: 3
       maxReplicas: 10
       metrics:
         - type: Resource
           resource:
             name: cpu
             target:
               type: Utilization
               averageUtilization: 70
     ```

   - Примените и проверьте статус:

     ```bash
     kubectl apply -f hpa.yaml
     kubectl get hpa my-app-hpa
     ```