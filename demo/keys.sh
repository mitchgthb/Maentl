#!/usr/bin/env bash
# Makes the certificates of the demo, once: for the connection with the database and for the server's own keys.
set -euo pipefail
cd /keys
[ -e done ] && exit 0
umask 077
rm -f -- *

openssl req -x509 -newkey rsa:3072 -nodes -keyout ca.key -out ca.crt -days 3650 -subj "/CN=Midiora demo database" 2>/dev/null
openssl req -newkey rsa:3072 -nodes -keyout db.key -out db.csr -subj "/CN=db" 2>/dev/null
openssl x509 -req -in db.csr -CA ca.crt -CAkey ca.key -days 3650 -out db.crt -extfile <(echo "subjectAltName=DNS:db") 2>/dev/null
rm ca.key db.csr # nothing else is ever signed with it

for use in signing:digitalSignature encryption:keyEncipherment protection:keyEncipherment; do
    name="${use%%:*}"
    openssl req -x509 -newkey rsa:3072 -nodes -keyout "$name.key" -out "$name.crt" -days 3650 -subj "/CN=midiora-demo-$name" -addext "keyUsage=critical,${use#*:}" 2>/dev/null
    openssl pkcs12 -export -inkey "$name.key" -in "$name.crt" -out "$name.pfx" -passout env:KEY_PASSWORD
    rm "$name.key" "$name.crt"
done
chown 70:70 db.key db.crt        # postgres
chown "${APP_UID:-1654}" ./*.pfx # the API
chmod 755 . && chmod 644 ca.crt
touch done
echo "Certificates made."
