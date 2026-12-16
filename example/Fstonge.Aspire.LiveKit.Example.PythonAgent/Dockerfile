FROM python:3.11-slim

WORKDIR /app

# LiveKit's native RTC library requires glib
RUN apt-get update \
    && apt-get install -y --no-install-recommends libglib2.0-0 \
    && rm -rf /var/lib/apt/lists/*

COPY requirements.txt .
RUN pip install --no-cache-dir -r requirements.txt

COPY . .

# Run the LiveKit Agent worker
CMD ["python", "main.py", "start"]
