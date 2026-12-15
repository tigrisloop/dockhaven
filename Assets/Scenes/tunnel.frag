void mainImage(out vec4 o,vec2 fc){
 vec2 uv=(fc-.5*iResolution)/iResolution.y;
 uv+=vec2(sin(iTime*.3),cos(iTime*.23))*.06;
 float r=length(uv),a=atan(uv.y,uv.x);
 float z=.45/max(r,.001)+iTime*1.4;
 float dz=.5-abs(fract(z*.5)-.5);
 float da=.5-abs(fract(a*3.8197+iTime*.05)-.5);
 float grid=smoothstep(.07,.0,dz)+smoothstep(.035,.0,da)*.8;
 vec3 c1=pal(z*.04+iTime*.02,vec3(.5),vec3(.5),vec3(1.),vec3(.0,.33,.67));
 vec3 col=c1*grid*1.2+c1*.08*(.5+.5*sin(z*2.));
 float fog=smoothstep(.0,.55,r);
 col*=fog;col+=vec3(.5,.2,.9)*exp(-r*5.)*.3;
 o=vec4(col,1.);
}
