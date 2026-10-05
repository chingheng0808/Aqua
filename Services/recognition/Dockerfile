# MyAqua 照片重建服務：不需要 GPU。金鑰與權杖以環境變數提供，不放進映像檔。
FROM python:3.12-slim
WORKDIR /app
COPY pyproject.toml ./
COPY recognition ./recognition
COPY config ./config
COPY catalog ./catalog
COPY prompts ./prompts
RUN pip install --no-cache-dir .
ENV PYTHONUNBUFFERED=1 AQ_ROOT=/app
EXPOSE 8080
CMD ["uvicorn", "recognition.service:main", "--factory", "--host", "0.0.0.0", "--port", "8080"]
