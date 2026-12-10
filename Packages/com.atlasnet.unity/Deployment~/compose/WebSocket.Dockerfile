FROM python:3.13-slim
RUN pip install --no-cache-dir websockify==0.13.0
ENTRYPOINT ["websockify"]
