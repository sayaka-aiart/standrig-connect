// Private implementation included after Graphics. Input textures contain premultiplied BGRA bytes.
struct MeshVertex { float x,y,u,v,opacity; };
// Multiply/screen colors on a premultiplied texel: rgb*m, then the screen pass rgb + s*a - rgb*s
// (the straight-alpha formula times alpha). The identity colors leave the texel bit-for-bit unchanged.
#define CONNECT_COLOR_PASS "cbuffer Colors:register(b1){float4 multiplyColor;float4 screenColor;};\n" \
    "Texture2D tex:register(t0);Texture2D<float2> tone:register(t2);SamplerState samp:register(s0);\n" \
    "float4 colored(float2 uv){float4 c=tex.Sample(samp,uv);c.rgb*=multiplyColor.rgb;\n" \
    "c.rgb=c.rgb+screenColor.rgb*c.a-c.rgb*screenColor.rgb;\n" \
    "if(multiplyColor.w>0){float2 t=tone.SampleLevel(samp,uv,0);c.rgb=c.rgb*(1-t.r)+t.g*c.a;}return c;}\n"
extern "C" __declspec(dllexport) HRESULT __cdecl ConnectUpdateTexture(Graphics* g,UINT id,const BYTE* bytes,UINT length){
    if(!g||id>=g->textures.size()||!bytes)return E_INVALIDARG;
    ComPtr<ID3D11Resource> resource;g->textures[id]->GetResource(&resource);ComPtr<ID3D11Texture2D> texture;HRESULT hr=resource.As(&texture);if(FAILED(hr))return hr;
    D3D11_TEXTURE2D_DESC d;texture->GetDesc(&d);if(length!=d.Width*d.Height*4)return E_INVALIDARG;
    g->context->UpdateSubresource(texture.Get(),0,nullptr,bytes,d.Width*4,0);return g->device->GetDeviceRemovedReason();
}
static HRESULT PrepareMesh(Graphics* g) {
    if(g->vertexShader)return S_OK;
    const char* shader=CONNECT_COLOR_PASS R"(
struct V {float2 p:POSITION;float2 uv:TEXCOORD0;float opacity:TEXCOORD1;};
struct P {float4 p:SV_POSITION;float2 uv:TEXCOORD0;float opacity:TEXCOORD1;};
P vs(V v){P p;p.p=float4(v.p,0,1);p.uv=v.uv;p.opacity=v.opacity;return p;}
float4 ps(P p):SV_TARGET{return colored(p.uv)*p.opacity;}
)";
    ComPtr<ID3DBlob> vs,ps,error;
    HRESULT hr=D3DCompile(shader,strlen(shader),nullptr,nullptr,nullptr,"vs","vs_4_0",D3DCOMPILE_ENABLE_STRICTNESS,0,&vs,&error);
    if(FAILED(hr))return hr;
    hr=D3DCompile(shader,strlen(shader),nullptr,nullptr,nullptr,"ps","ps_4_0",D3DCOMPILE_ENABLE_STRICTNESS,0,&ps,&error);
    if(FAILED(hr))return hr;
    // Create shader last: it is the initialization-complete flag.
    hr=g->device->CreatePixelShader(ps->GetBufferPointer(),ps->GetBufferSize(),nullptr,&g->pixelShader);if(FAILED(hr))return hr;
    D3D11_INPUT_ELEMENT_DESC elements[]={
        {"POSITION",0,DXGI_FORMAT_R32G32_FLOAT,0,0,D3D11_INPUT_PER_VERTEX_DATA,0},
        {"TEXCOORD",0,DXGI_FORMAT_R32G32_FLOAT,0,8,D3D11_INPUT_PER_VERTEX_DATA,0},
        {"TEXCOORD",1,DXGI_FORMAT_R32_FLOAT,0,16,D3D11_INPUT_PER_VERTEX_DATA,0}};
    hr=g->device->CreateInputLayout(elements,3,vs->GetBufferPointer(),vs->GetBufferSize(),&g->layout);if(FAILED(hr))return hr;
    D3D11_SAMPLER_DESC sd={};sd.Filter=D3D11_FILTER_MIN_MAG_MIP_LINEAR;sd.AddressU=sd.AddressV=sd.AddressW=D3D11_TEXTURE_ADDRESS_CLAMP;sd.MaxLOD=D3D11_FLOAT32_MAX;
    hr=g->device->CreateSamplerState(&sd,&g->sampler);if(FAILED(hr))return hr;
    D3D11_BLEND_DESC bd={};auto& rt=bd.RenderTarget[0];rt.BlendEnable=TRUE;rt.SrcBlend=D3D11_BLEND_ONE;rt.DestBlend=D3D11_BLEND_INV_SRC_ALPHA;
    rt.BlendOp=rt.BlendOpAlpha=D3D11_BLEND_OP_ADD;rt.SrcBlendAlpha=D3D11_BLEND_ONE;rt.DestBlendAlpha=D3D11_BLEND_INV_SRC_ALPHA;rt.RenderTargetWriteMask=D3D11_COLOR_WRITE_ENABLE_ALL;
    hr=g->device->CreateBlendState(&bd,&g->blend);if(FAILED(hr))return hr;
    D3D11_RASTERIZER_DESC rd={};rd.FillMode=D3D11_FILL_SOLID;rd.CullMode=D3D11_CULL_NONE;rd.DepthClipEnable=TRUE;
    hr=g->device->CreateRasterizerState(&rd,&g->raster);if(FAILED(hr))return hr;
    D3D11_BUFFER_DESC cd={};cd.ByteWidth=sizeof(g->colors);cd.Usage=D3D11_USAGE_DEFAULT;cd.BindFlags=D3D11_BIND_CONSTANT_BUFFER;
    D3D11_SUBRESOURCE_DATA initial={};initial.pSysMem=g->colors;
    hr=g->device->CreateBuffer(&cd,&initial,&g->colorBuffer);if(FAILED(hr))return hr;
    return g->device->CreateVertexShader(vs->GetBufferPointer(),vs->GetBufferSize(),nullptr,&g->vertexShader);
}
extern "C" __declspec(dllexport) HRESULT __cdecl ConnectUploadTexture(Graphics* g,UINT width,UINT height,const BYTE* bytes,UINT length,UINT* id) {
    if(!g||!bytes||!id||!width||!height||g->textures.size()>=1024)return E_INVALIDARG;
    const UINT maxDimension=TextureMaxDimension(g);
    if(width>maxDimension||height>maxDimension||length!=4ull*width*height)return E_INVALIDARG;
    D3D11_TEXTURE2D_DESC d={};d.Width=width;d.Height=height;d.MipLevels=1;d.ArraySize=1;d.Format=DXGI_FORMAT_B8G8R8A8_UNORM;d.SampleDesc.Count=1;d.Usage=D3D11_USAGE_DEFAULT;d.BindFlags=D3D11_BIND_SHADER_RESOURCE;
    D3D11_SUBRESOURCE_DATA data={};data.pSysMem=bytes;data.SysMemPitch=width*4;
    ComPtr<ID3D11Texture2D> texture;HRESULT hr=g->device->CreateTexture2D(&d,&data,&texture);if(FAILED(hr))return hr;
    ComPtr<ID3D11ShaderResourceView> view;hr=g->device->CreateShaderResourceView(texture.Get(),nullptr,&view);if(FAILED(hr))return hr;
    try{g->textures.push_back(view);}catch(const std::bad_alloc&){return E_OUTOFMEMORY;}
    *id=static_cast<UINT>(g->textures.size()-1);return S_OK;
}
extern "C" __declspec(dllexport) HRESULT __cdecl ConnectBeginModel(Graphics* g) {
    if(!g)return E_INVALIDARG;HRESULT hr=PrepareMesh(g);if(FAILED(hr))return hr;
    g->groupStage=0;ID3D11ShaderResourceView* empty[2]={nullptr,nullptr};g->context->PSSetShaderResources(0,2,empty);
    const float clear[4]={0,0,0,0};g->context->ClearRenderTargetView(g->target.Get(),clear);
    g->context->OMSetRenderTargets(1,g->target.GetAddressOf(),nullptr);g->context->OMSetBlendState(g->blend.Get(),nullptr,0xffffffff);
    D3D11_TEXTURE2D_DESC d;g->frame->GetDesc(&d);D3D11_VIEWPORT vp={0,0,static_cast<float>(d.Width),static_cast<float>(d.Height),0,1};
    g->context->RSSetViewports(1,&vp);g->context->RSSetState(g->raster.Get());g->context->IASetInputLayout(g->layout.Get());g->context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    g->context->VSSetShader(g->vertexShader.Get(),nullptr,0);g->context->PSSetShader(g->pixelShader.Get(),nullptr,0);g->context->PSSetSamplers(0,1,g->sampler.GetAddressOf());
    g->context->PSSetConstantBuffers(1,1,g->colorBuffer.GetAddressOf());return S_OK;
}
// Multiply rgb then screen rgb, each 0..1, for the meshes drawn after this call.
extern "C" __declspec(dllexport) HRESULT __cdecl ConnectSetColors(Graphics* g,const float* colors){
    if(!g||!g->colorBuffer||!colors)return E_INVALIDARG;
    for(int i=0;i<6;i++)if(!std::isfinite(colors[i])||colors[i]<0||colors[i]>1)return E_INVALIDARG;
    const float next[8]={colors[0],colors[1],colors[2],g->colors[3],colors[3],colors[4],colors[5],0};
    if(std::equal(next,next+8,g->colors))return S_OK;
    std::copy(next,next+8,g->colors);g->context->UpdateSubresource(g->colorBuffer.Get(),0,nullptr,g->colors,0,0);return S_OK;
}
// Sample premultiplied black/white coverage independently, so adjacent highlights
// and shadows interpolate like source-atop without changing mesh or mask alpha.
extern "C" __declspec(dllexport) HRESULT __cdecl ConnectSetToneMap(Graphics* g,const BYTE* data,UINT length){
    constexpr UINT side=32, pitch=side*2;
    if(!g||!g->colorBuffer||length!=(data?side*pitch:0))return E_INVALIDARG;
    if(data&&!g->toneView){
        D3D11_TEXTURE2D_DESC d={};
        d.Width=d.Height=side;d.MipLevels=d.ArraySize=d.SampleDesc.Count=1;
        d.Format=DXGI_FORMAT_R8G8_UNORM;d.Usage=D3D11_USAGE_DEFAULT;d.BindFlags=D3D11_BIND_SHADER_RESOURCE;
        ComPtr<ID3D11Texture2D> texture;
        HRESULT hr=g->device->CreateTexture2D(&d,nullptr,&texture);if(FAILED(hr))return hr;
        hr=g->device->CreateShaderResourceView(texture.Get(),nullptr,&g->toneView);if(FAILED(hr))return hr;
        g->toneTexture=texture;
    }
    if(data)g->context->UpdateSubresource(g->toneTexture.Get(),0,nullptr,data,pitch,0);
    ID3D11ShaderResourceView* view=data?g->toneView.Get():nullptr;
    g->context->PSSetShaderResources(2,1,&view);
    const float enabled=data?1.f:0.f;
    if(g->colors[3]!=enabled){
        g->colors[3]=enabled;
        g->context->UpdateSubresource(g->colorBuffer.Get(),0,nullptr,g->colors,0,0);
    }
    return g->device->GetDeviceRemovedReason();
}
static HRESULT MakeSurface(Graphics* g,ComPtr<ID3D11Texture2D>& texture,ComPtr<ID3D11RenderTargetView>& target,ComPtr<ID3D11ShaderResourceView>& view);
static HRESULT PreparePlus(Graphics* g){
    if(!g->additiveFrame){HRESULT hr=MakeSurface(g,g->additiveFrame,g->additiveTarget,g->additiveView);if(FAILED(hr))return hr;}
    if(g->plusPixel)return S_OK;
    const char* code=CONNECT_COLOR_PASS R"(
struct P {float4 p:SV_POSITION;float2 uv:TEXCOORD0;float opacity:TEXCOORD1;};
float4 isolate(P p):SV_TARGET{return colored(p.uv);}
float4 vs(uint id:SV_VertexID):SV_POSITION {float2 p=float2((id<<1)&2,id&2);return float4(p*float2(2,-2)+float2(-1,1),0,1);}
cbuffer Fade:register(b0){float opacity;float3 padding;};
float4 plus(float4 p:SV_POSITION):SV_TARGET{return round(tex.Load(int3(p.xy,0))*opacity*255.0)/255.0;}
)";
    ComPtr<ID3DBlob> vs,ps,isolate,error;HRESULT hr=D3DCompile(code,strlen(code),nullptr,nullptr,nullptr,"vs","vs_4_0",0,0,&vs,&error);if(FAILED(hr))return hr;
    hr=D3DCompile(code,strlen(code),nullptr,nullptr,nullptr,"isolate","ps_4_0",0,0,&isolate,&error);if(FAILED(hr))return hr;
    hr=D3DCompile(code,strlen(code),nullptr,nullptr,nullptr,"plus","ps_4_0",0,0,&ps,&error);if(FAILED(hr))return hr;
    hr=g->device->CreateVertexShader(vs->GetBufferPointer(),vs->GetBufferSize(),nullptr,&g->plusVertex);if(FAILED(hr))return hr;
    hr=g->device->CreatePixelShader(isolate->GetBufferPointer(),isolate->GetBufferSize(),nullptr,&g->isolatePixel);if(FAILED(hr))return hr;
    D3D11_BLEND_DESC bd={};auto& rt=bd.RenderTarget[0];rt.BlendEnable=TRUE;rt.SrcBlend=rt.DestBlend=rt.SrcBlendAlpha=rt.DestBlendAlpha=D3D11_BLEND_ONE;
    rt.BlendOp=rt.BlendOpAlpha=D3D11_BLEND_OP_ADD;rt.RenderTargetWriteMask=D3D11_COLOR_WRITE_ENABLE_ALL;
    hr=g->device->CreateBlendState(&bd,&g->plusBlend);if(FAILED(hr))return hr;
    D3D11_BUFFER_DESC cb={};cb.ByteWidth=16;cb.Usage=D3D11_USAGE_DEFAULT;cb.BindFlags=D3D11_BIND_CONSTANT_BUFFER;
    hr=g->device->CreateBuffer(&cb,nullptr,&g->plusOpacity);if(FAILED(hr))return hr;
    return g->device->CreatePixelShader(ps->GetBufferPointer(),ps->GetBufferSize(),nullptr,&g->plusPixel);
}
static HRESULT UploadBuffer(Graphics* g,ComPtr<ID3D11Buffer>& buffer,UINT& capacity,UINT flags,const void* data,UINT bytes) {
    if(bytes>capacity){D3D11_BUFFER_DESC d={};d.ByteWidth=bytes;d.Usage=D3D11_USAGE_DYNAMIC;d.BindFlags=flags;d.CPUAccessFlags=D3D11_CPU_ACCESS_WRITE;
        ComPtr<ID3D11Buffer> next;HRESULT hr=g->device->CreateBuffer(&d,nullptr,&next);if(FAILED(hr))return hr;buffer=next;capacity=bytes;}
    D3D11_MAPPED_SUBRESOURCE mapped={};HRESULT hr=g->context->Map(buffer.Get(),0,D3D11_MAP_WRITE_DISCARD,0,&mapped);if(FAILED(hr))return hr;
    memcpy(mapped.pData,data,bytes);g->context->Unmap(buffer.Get(),0);return S_OK;
}
extern "C" __declspec(dllexport) HRESULT __cdecl ConnectSetBlendMode(Graphics* g,int mode){if(!g||mode<0||mode>3)return E_INVALIDARG;g->blendMode=mode;return S_OK;}
// Multiply and screen are separable blends of premultiplied colors, so the output merger computes them
// in primitive order (self-overlapping meshes included) without reading the destination in a shader:
//   multiply: s(1 - da) + d(s + 1 - sa)   (dual-source: the shader's second output is s + 1 - sa)
//   screen:   s + d(1 - s)
// Alpha is s.a + d.a(1 - s.a) for both, as for normal blending.
static HRESULT PrepareHardwareBlend(Graphics* g){
    if(g->multiplyPixel)return S_OK;
    const char* code=CONNECT_COLOR_PASS R"(
struct P {float4 p:SV_POSITION;float2 uv:TEXCOORD0;float opacity:TEXCOORD1;};
struct O {float4 color:SV_Target0;float4 factor:SV_Target1;};
O ps(P p){float4 s=colored(p.uv)*p.opacity;O o;o.color=s;o.factor=float4(s.rgb+(1-s.a),1);return o;}
)";
    ComPtr<ID3DBlob> compiled,error;
    HRESULT hr=D3DCompile(code,strlen(code),nullptr,nullptr,nullptr,"ps","ps_4_0",D3DCOMPILE_ENABLE_STRICTNESS,0,&compiled,&error);if(FAILED(hr))return hr;
    D3D11_BLEND_DESC bd={};auto& rt=bd.RenderTarget[0];rt.BlendEnable=TRUE;rt.BlendOp=rt.BlendOpAlpha=D3D11_BLEND_OP_ADD;rt.RenderTargetWriteMask=D3D11_COLOR_WRITE_ENABLE_ALL;
    rt.SrcBlendAlpha=D3D11_BLEND_ONE;rt.DestBlendAlpha=D3D11_BLEND_INV_SRC_ALPHA;
    rt.SrcBlend=D3D11_BLEND_INV_DEST_ALPHA;rt.DestBlend=D3D11_BLEND_SRC1_COLOR;
    hr=g->device->CreateBlendState(&bd,&g->multiplyBlend);if(FAILED(hr))return hr;
    rt.SrcBlend=D3D11_BLEND_ONE;rt.DestBlend=D3D11_BLEND_INV_SRC_COLOR;
    hr=g->device->CreateBlendState(&bd,&g->screenBlend);if(FAILED(hr))return hr;
    // Created last: it is the initialization-complete flag.
    return g->device->CreatePixelShader(compiled->GetBufferPointer(),compiled->GetBufferSize(),nullptr,&g->multiplyPixel);
}
extern "C" __declspec(dllexport) HRESULT __cdecl ConnectDrawMesh(Graphics* g,UINT texture,const MeshVertex* vertices,UINT vertexCount,const UINT* indices,UINT indexCount) {
    if(!g||!g->vertexShader||texture>=g->textures.size()||!vertices||!indices||!vertexCount||vertexCount>1000000||!indexCount||indexCount>3000000||indexCount%3)return E_INVALIDARG;
    for(UINT i=0;i<vertexCount;i++){const auto& v=vertices[i];if(!std::isfinite(v.x)||!std::isfinite(v.y)||!std::isfinite(v.u)||!std::isfinite(v.v)||!std::isfinite(v.opacity)||v.opacity<0||v.opacity>1)return E_INVALIDARG;}
    // Part opacity is uniform in StandRig's render packets.
    if(g->blendMode==3)for(UINT i=1;i<vertexCount;i++)if(vertices[i].opacity!=vertices[0].opacity)return E_INVALIDARG;
    for(UINT i=0;i<indexCount;i++)if(indices[i]>=vertexCount)return E_INVALIDARG;
    HRESULT hr=UploadBuffer(g,g->vertices,g->vertexCapacity,D3D11_BIND_VERTEX_BUFFER,vertices,vertexCount*sizeof(MeshVertex));if(FAILED(hr))return hr;
    hr=UploadBuffer(g,g->indices,g->indexCapacity,D3D11_BIND_INDEX_BUFFER,indices,indexCount*sizeof(UINT));if(FAILED(hr))return hr;
    UINT stride=sizeof(MeshVertex),offset=0;g->context->IASetVertexBuffers(0,1,g->vertices.GetAddressOf(),&stride,&offset);g->context->IASetIndexBuffer(g->indices.Get(),DXGI_FORMAT_R32_UINT,0);
    g->context->PSSetShaderResources(0,1,g->textures[texture].GetAddressOf());
    if(g->blendMode==3){
        // Canvas lighter: first finish ONE mesh with normal alpha, then add its
        // premultiplied RGB AND alpha exactly once. Overlapping triangles must
        // not receive the crossfade weight more than once.
        hr=PreparePlus(g);if(FAILED(hr))return hr;
        const float clear[4]={0,0,0,0};g->context->ClearRenderTargetView(g->additiveTarget.Get(),clear);
        g->context->OMSetRenderTargets(1,g->additiveTarget.GetAddressOf(),nullptr);
        g->context->PSSetShader(g->isolatePixel.Get(),nullptr,0);g->context->OMSetBlendState(g->blend.Get(),nullptr,0xffffffff);
        g->context->DrawIndexed(indexCount,0,0);
        ID3D11ShaderResourceView* empty=nullptr;g->context->PSSetShaderResources(0,1,&empty);
        auto target=g->groupStage==1?g->contentTarget.Get():g->groupStage==2?g->maskTarget.Get():g->target.Get();
        g->context->OMSetRenderTargets(1,&target,nullptr);
        float fade[4]={vertices[0].opacity,0,0,0};g->context->UpdateSubresource(g->plusOpacity.Get(),0,nullptr,fade,0,0);
        g->context->PSSetConstantBuffers(0,1,g->plusOpacity.GetAddressOf());g->context->PSSetShaderResources(0,1,g->additiveView.GetAddressOf());
        g->context->IASetInputLayout(nullptr);g->context->VSSetShader(g->plusVertex.Get(),nullptr,0);g->context->PSSetShader(g->plusPixel.Get(),nullptr,0);
        g->context->OMSetBlendState(g->plusBlend.Get(),nullptr,0xffffffff);g->context->Draw(3,0);
        g->context->PSSetShaderResources(0,1,&empty);g->context->IASetInputLayout(g->layout.Get());g->context->VSSetShader(g->vertexShader.Get(),nullptr,0);
        g->context->PSSetShader(g->pixelShader.Get(),nullptr,0);g->context->OMSetBlendState(g->blend.Get(),nullptr,0xffffffff);
        return g->device->GetDeviceRemovedReason();
    }
    if(g->blendMode==1||g->blendMode==2){
        hr=PrepareHardwareBlend(g);if(FAILED(hr))return hr;
        if(g->blendMode==1){g->context->PSSetShader(g->multiplyPixel.Get(),nullptr,0);g->context->OMSetBlendState(g->multiplyBlend.Get(),nullptr,0xffffffff);}
        else g->context->OMSetBlendState(g->screenBlend.Get(),nullptr,0xffffffff);
        g->context->DrawIndexed(indexCount,0,0);
        g->context->PSSetShader(g->pixelShader.Get(),nullptr,0);g->context->OMSetBlendState(g->blend.Get(),nullptr,0xffffffff);
    }
    else g->context->DrawIndexed(indexCount,0,0);
    return g->device->GetDeviceRemovedReason();
}
extern "C" __declspec(dllexport) HRESULT __cdecl ConnectEndModel(Graphics* g,BOOL present) {
    if(!g||g->groupStage!=0)return E_INVALIDARG;if(!present){g->context->Flush();return g->device->GetDeviceRemovedReason();}
    ComPtr<ID3D11Texture2D> back;HRESULT hr=g->swap->GetBuffer(0,IID_PPV_ARGS(&back));if(FAILED(hr))return hr;
    g->context->CopyResource(back.Get(),g->frame.Get());hr=g->swap->Present(0,DXGI_PRESENT_DO_NOT_WAIT);
    return hr==DXGI_ERROR_WAS_STILL_DRAWING||hr==DXGI_STATUS_OCCLUDED?S_FALSE:hr;
}

static HRESULT MakeSurface(Graphics* g,ComPtr<ID3D11Texture2D>& texture,ComPtr<ID3D11RenderTargetView>& target,ComPtr<ID3D11ShaderResourceView>& view){
    D3D11_TEXTURE2D_DESC d;g->frame->GetDesc(&d);
    HRESULT hr=g->device->CreateTexture2D(&d,nullptr,&texture);if(FAILED(hr))return hr;
    hr=g->device->CreateRenderTargetView(texture.Get(),nullptr,&target);if(FAILED(hr))return hr;
    return g->device->CreateShaderResourceView(texture.Get(),nullptr,&view);
}
extern "C" __declspec(dllexport) HRESULT __cdecl ConnectBeginClip(Graphics* g){
    if(!g||!g->vertexShader||g->groupStage!=0)return E_INVALIDARG;
    if(!g->compositePixel){
        HRESULT hr=MakeSurface(g,g->contentFrame,g->contentTarget,g->contentView);if(FAILED(hr))return hr;
        hr=MakeSurface(g,g->maskFrame,g->maskTarget,g->maskView);if(FAILED(hr))return hr;
        const char* code=R"(
float4 vs(uint id:SV_VertexID):SV_POSITION {float2 p=float2((id<<1)&2,id&2);return float4(p*float2(2,-2)+float2(-1,1),0,1);}
Texture2D content:register(t0);Texture2D mask:register(t1);
float4 ps(float4 pos:SV_POSITION):SV_TARGET {int3 p=int3(pos.xy,0);return content.Load(p)*mask.Load(p).a;}
float4 inverted(float4 pos:SV_POSITION):SV_TARGET {int3 p=int3(pos.xy,0);return content.Load(p)*(1-mask.Load(p).a);}
)";
        ComPtr<ID3DBlob> vs,ps,invert,error;
        hr=D3DCompile(code,strlen(code),nullptr,nullptr,nullptr,"vs","vs_4_0",D3DCOMPILE_ENABLE_STRICTNESS,0,&vs,&error);if(FAILED(hr))return hr;
        hr=D3DCompile(code,strlen(code),nullptr,nullptr,nullptr,"ps","ps_4_0",D3DCOMPILE_ENABLE_STRICTNESS,0,&ps,&error);if(FAILED(hr))return hr;
        hr=D3DCompile(code,strlen(code),nullptr,nullptr,nullptr,"inverted","ps_4_0",D3DCOMPILE_ENABLE_STRICTNESS,0,&invert,&error);if(FAILED(hr))return hr;
        hr=g->device->CreateVertexShader(vs->GetBufferPointer(),vs->GetBufferSize(),nullptr,&g->compositeVertex);if(FAILED(hr))return hr;
        hr=g->device->CreatePixelShader(invert->GetBufferPointer(),invert->GetBufferSize(),nullptr,&g->compositeInvertPixel);if(FAILED(hr))return hr;
        // Created last: it is the initialization-complete flag.
        hr=g->device->CreatePixelShader(ps->GetBufferPointer(),ps->GetBufferSize(),nullptr,&g->compositePixel);if(FAILED(hr))return hr;
    }
    ID3D11ShaderResourceView* empty[2]={nullptr,nullptr};g->context->PSSetShaderResources(0,2,empty);
    const float clear[4]={0,0,0,0};g->context->ClearRenderTargetView(g->contentTarget.Get(),clear);g->context->ClearRenderTargetView(g->maskTarget.Get(),clear);
    g->context->OMSetRenderTargets(1,g->contentTarget.GetAddressOf(),nullptr);g->groupStage=1;return S_OK;
}
extern "C" __declspec(dllexport) HRESULT __cdecl ConnectClipMask(Graphics* g){
    if(!g||g->groupStage!=1)return E_INVALIDARG;
    g->context->OMSetRenderTargets(1,g->maskTarget.GetAddressOf(),nullptr);g->groupStage=2;return S_OK;
}
// Composites the clipped content through the mask: content x mask alpha, or x (1 - mask alpha) for an
// inverted clip (the content shows where the masks do not cover it).
static HRESULT EndClip(Graphics* g,ID3D11PixelShader* composite){
    if(!g||g->groupStage!=2)return E_INVALIDARG;
    g->context->OMSetRenderTargets(1,g->target.GetAddressOf(),nullptr);
    ID3D11ShaderResourceView* views[2]={g->contentView.Get(),g->maskView.Get()};g->context->PSSetShaderResources(0,2,views);
    g->context->IASetInputLayout(nullptr);g->context->VSSetShader(g->compositeVertex.Get(),nullptr,0);g->context->PSSetShader(composite,nullptr,0);
    g->context->Draw(3,0);
    ID3D11ShaderResourceView* empty[2]={nullptr,nullptr};g->context->PSSetShaderResources(0,2,empty);
    g->context->IASetInputLayout(g->layout.Get());g->context->VSSetShader(g->vertexShader.Get(),nullptr,0);g->context->PSSetShader(g->pixelShader.Get(),nullptr,0);
    g->groupStage=0;return g->device->GetDeviceRemovedReason();
}
extern "C" __declspec(dllexport) HRESULT __cdecl ConnectEndClip(Graphics* g){return g?EndClip(g,g->compositePixel.Get()):E_INVALIDARG;}
extern "C" __declspec(dllexport) HRESULT __cdecl ConnectEndClipInverted(Graphics* g){return g?EndClip(g,g->compositeInvertPixel.Get()):E_INVALIDARG;}
extern "C" __declspec(dllexport) HRESULT __cdecl ConnectReadFrame(Graphics* g,BYTE* bytes,UINT length) {
    if(!g||!bytes)return E_INVALIDARG;D3D11_TEXTURE2D_DESC d;g->frame->GetDesc(&d);if(length!=d.Width*d.Height*4)return E_INVALIDARG;
    UINT ignored;HRESULT hr=ConnectReadPixel(g,&ignored);if(FAILED(hr))return hr;
    D3D11_MAPPED_SUBRESOURCE mapped={};hr=g->context->Map(g->staging.Get(),0,D3D11_MAP_READ,0,&mapped);if(FAILED(hr))return hr;
    for(UINT y=0;y<d.Height;y++)memcpy(bytes+y*d.Width*4,static_cast<BYTE*>(mapped.pData)+y*mapped.RowPitch,d.Width*4);
    g->context->Unmap(g->staging.Get(),0);return S_OK;
}
