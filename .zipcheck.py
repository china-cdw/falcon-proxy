import zipfile
z = zipfile.ZipFile('dist/Falcon-green-win64.zip')
for n in z.namelist():
    if n.endswith(('Falcon.exe','server.js','healthcheck.ps1','README.md')):
        print(n, z.getinfo(n).file_size)
print('entries', len(z.namelist()))
