FROM python:3.13-slim
COPY --from=tooling /serve-web.py /opt/atlasnet/serve-web.py
COPY . /site
CMD ["python", "/opt/atlasnet/serve-web.py"]
